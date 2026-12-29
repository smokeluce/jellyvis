using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.Input;
using AvaloniaWebView;
using Microsoft.Web.WebView2.Core;
using JellyVis.Host.Services;
using JellyVis.Host.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.IO;

namespace JellyVis.Host;

public partial class MainWindow : Window
{
    private readonly SettingsService? _settings;
    private readonly PresetService?   _presets;
    private readonly AudioCaptureService? _audio;

    private WebView?      _webView;
    private CoreWebView2? _core;

    private bool      _isReady      = false;
    private bool      _isFullscreen = false;
    private DateTime  _lastFrameTime = DateTime.MinValue;

    private double     _windowedWidth    = 200;
    private double     _windowedHeight   = 113;
    private PixelPoint _windowedPosition;

    private double _sensitivity = 1.0;

    private bool _isOffScreen = false;

    public bool IsWindowVisible() => !_isOffScreen;

    public void MoveOffScreen()
    {
        _isOffScreen = true;
        Position = new PixelPoint(-32000, -32000);
    }

    public void MoveOnScreen()
    {
        _isOffScreen = false;
        PositionBottomRight();
        Activate();
    }

    public void SetSensitivity(double value)
    {
        _sensitivity = value;
        if (_isReady) SendJson(new { type = "setSensitivity", value });
    }

    private static void D(string msg) =>
        System.Diagnostics.Debug.WriteLine($"[JellyVis] {msg}");

    public MainWindow() { AvaloniaXamlLoader.Load(this); }

    public MainWindow(SettingsService settings, PresetService presets) : this()
    {
        _settings = settings;
        _presets  = presets;
        _audio    = AudioCaptureService.Instance;

        // Restore persisted size if available
        if (_settings?.State.WindowedWidth > 0)  _windowedWidth  = _settings.State.WindowedWidth;
        if (_settings?.State.WindowedHeight > 0) _windowedHeight = _settings.State.WindowedHeight;
        this.Width  = _windowedWidth;
        this.Height = _windowedHeight;
        this.KeyDown += OnKeyDown;

        Position = new PixelPoint(-9999, -9999);

        Opened  += (_, _) => { PositionBottomRight(); SetupWebView(); };
        Closing += (_, _) => SaveWindowState();

        if (_audio != null) _audio.AudioFrameAvailable += OnAudioFrame;
    }

    // -------------------------------------------------------------------------
    // WebView setup
    // -------------------------------------------------------------------------
    private void SetupWebView()
    {
        _webView = this.FindControl<WebView>("MainWebView");
        if (_webView == null) { D("FATAL: MainWebView not found"); return; }

        string assetsPath = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Assets"));

        _webView.WebViewCreated += (s, e) =>
        {
            try { _core = (CoreWebView2)((dynamic)_webView!).PlatformWebView!.CoreWebView2; }
            catch (Exception ex) { D($"CoreWebView2 failed: {ex.Message}"); return; }
            if (_core == null) { D("_core null"); return; }

            try
            {
                _core.Settings.AreDevToolsEnabled = true;
                _core.Settings.IsWebMessageEnabled = true;
                _core.SetVirtualHostNameToFolderMapping(
                    "jellyvis.local", assetsPath, CoreWebView2HostResourceAccessKind.Allow);

                _core.WebMessageReceived += (sender, args) =>
                {
                    try
                    {
                        // JS sends via postMessage(object) — arrives as WebMessageAsString
                        string raw = args.WebMessageAsJson;
                        // WebMessageAsJson wraps strings in extra quotes — unwrap if needed
                        if (raw.StartsWith("\"")) raw = System.Text.Json.JsonSerializer.Deserialize<string>(raw)!;
                        HandleWebMessage(raw);
                    }
                    catch (Exception ex) { D($"WebMessage parse error: {ex.Message} raw={args.WebMessageAsJson}"); }
                };

                // Track current URL via NavigationStarting so DOMContentLoaded
                // can filter out about:blank reloads
                string _currentUri = "";
                _core.NavigationStarting += (_, args) =>
                {
                    _currentUri = args.Uri ?? "";
                    // Disable cache for all jellyvis.local requests
                    if (args.RequestHeaders.Contains("Cache-Control"))
                        args.RequestHeaders.RemoveHeader("Cache-Control");
                    args.RequestHeaders.SetHeader("Cache-Control", "no-cache, no-store");
                    args.RequestHeaders.SetHeader("Pragma", "no-cache");
                };

                _core.NavigationCompleted += (_, args) =>
                {
                };

                _core.DOMContentLoaded += (_, args) =>
                {
                    if (!_currentUri.Contains("jellyvis.local")) return;
                    _isReady = false; // reset in case of reload
                    // Fallback: if jsReady never fires (webview channel not ready in time),
                    // send presets after 1 second anyway
                    System.Threading.Tasks.Task.Delay(1000).ContinueWith(_ =>
                    {
                        if (!_isReady)
                        {
                            _isReady = true;
                            Dispatcher.UIThread.Post(() => { SendPresetList(); SendSelectedPreset(); SendJson(new { type = "setSensitivity", value = _sensitivity }); });
                        }
                    });
                };

                // Inject console bridge so JS logs appear in debug output
                _core.AddScriptToExecuteOnDocumentCreatedAsync(
                    @"window.console.log = window.console.warn = window.console.error = function() {
                        const msg = Array.from(arguments).join(' ');
                        if (window.chrome && window.chrome.webview)
                            window.chrome.webview.postMessage({ type: 'consoleLog', msg });
                    };"
                );

                Dispatcher.UIThread.Post(() =>
                    _webView!.Url = new Uri($"http://jellyvis.local/index.html?v={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"));
            }
            catch (Exception ex) { D($"Bridge setup failed: {ex.Message}"); }
        };

        _webView.Url = new Uri("about:blank");
    }

    // -------------------------------------------------------------------------
    // Messages from JS → C# window commands
    // -------------------------------------------------------------------------
    private void HandleWebMessage(string json)
    {
        var msg = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json);
        if (msg == null || !msg.TryGetValue("type", out var typeEl)) return;
        var type = typeEl.GetString();

        switch (type)
        {
            case "consoleLog":
                break; // JS console bridge — silenced in release

            case "jsReady":
                if (!_isReady)
                {
                    _isReady = true;
                    Dispatcher.UIThread.Post(() => { SendPresetList(); SendSelectedPreset(); SendJson(new { type = "setSensitivity", value = _sensitivity }); });
                }
                break;

            case "presetChanged":
                if (msg.TryGetValue("id", out var idEl) && _settings != null)
                {
                    _settings.State.SelectedPreset = idEl.GetString() ?? "";
                    _settings.Save();
                }
                break;

            case "randomPreset":
                Dispatcher.UIThread.Post(SwitchToRandomPreset);
                break;

            case "toggleFullscreen":
                Dispatcher.UIThread.Post(ToggleFullscreen);
                break;

            case "moveBy":
                if (msg.TryGetValue("dx", out var dxEl) && msg.TryGetValue("dy", out var dyEl))
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        // JS gives screen pixel deltas already — no scaling needed
                        int dx = (int)dxEl.GetDouble();
                        int dy = (int)dyEl.GetDouble();
                        Position = new PixelPoint(Position.X + dx, Position.Y + dy);
                    });
                }
                break;

            case "resizeBy":
                if (msg.TryGetValue("dw", out var dwEl) && msg.TryGetValue("dh", out var dhEl)
                    && msg.TryGetValue("pdx", out var pdxEl) && msg.TryGetValue("pdy", out var pdyEl))
                {
                    Dispatcher.UIThread.Post(() =>
                    {
                        var scaling = GetScaling();
                        // dw/dh are CSS px deltas → convert to logical
                        double dw = dwEl.GetDouble() / scaling;
                        double dh = dhEl.GetDouble() / scaling;
                        // pdx/pdy are screen px position adjustments (for left/top edges)
                        int pdx = (int)pdxEl.GetDouble();
                        int pdy = (int)pdyEl.GetDouble();

                        Width  = Math.Max(160, Width  + dw);
                        Height = Math.Max(90,  Height + dh);
                        if (pdx != 0 || pdy != 0)
                            Position = new PixelPoint(Position.X + pdx, Position.Y + pdy);

                        SendJson(new { type = "resize" });
                    });
                }
                break;
        }
    }

    // -------------------------------------------------------------------------
    // Fullscreen
    // -------------------------------------------------------------------------
    private void ToggleFullscreen()
    {
        if (!_isFullscreen)
        {
            _windowedWidth    = Width;
            _windowedHeight   = Height;
            _windowedPosition = Position;

            var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
            if (screen == null) return;
            var b = screen.Bounds;
            Position = new PixelPoint(b.X, b.Y);
            Width    = b.Width  / screen.Scaling;
            Height   = b.Height / screen.Scaling;
            _isFullscreen = true;
        }
        else
        {
            Width    = _windowedWidth;
            Height   = _windowedHeight;
            Position = _windowedPosition;
            _isFullscreen = false;
        }

        SendJson(new { type = "resize" });
    }

    // -------------------------------------------------------------------------
    // Audio
    // -------------------------------------------------------------------------
    private void OnAudioFrame(AudioDataPacket packet)
    {
        if (!_isReady || (DateTime.Now - _lastFrameTime).TotalMilliseconds < 16) return;
        _lastFrameTime = DateTime.Now;
        Dispatcher.UIThread.Post(() =>
        {
            try { _core?.PostWebMessageAsJson(
                JsonSerializer.Serialize(new { type = "audioFrame", fft = packet.Fft, wave = packet.Wave })); }
            catch { }
        }, DispatcherPriority.Render);
    }

    // -------------------------------------------------------------------------
    // Keyboard (still works since the window gets key events even with WebView)
    // -------------------------------------------------------------------------
    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Space)  SwitchToRandomPreset();
        if (e.Key == Key.Escape && _isFullscreen) ToggleFullscreen();
    }

    // -------------------------------------------------------------------------
    // Presets
    // -------------------------------------------------------------------------
    public void SwitchToRandomPreset()
    {
        if (_presets?.Presets == null || _presets.Presets.Count == 0) return;
        string randomId = _presets.Presets[new Random().Next(_presets.Presets.Count)].Id;
        if (_settings != null) { _settings.State.SelectedPreset = randomId; SendSelectedPreset(); }
    }

    private void SendPresetList()
    {
        if (!_isReady || _presets == null) return;
        SendJson(new { type = "presetList", presets = _presets.Presets.Select(p => p.Id).ToList() });
    }

    private void SendSelectedPreset()
    {
        if (!_isReady) return;
        var id = _settings?.State.SelectedPreset;
        if (!string.IsNullOrWhiteSpace(id))
            SendJson(new { type = "setPreset", id });
        else if (_presets?.Presets.Count > 0)
            SendJson(new { type = "setPreset", id = _presets.Presets[0].Id });
    }

    private void SendJson(object obj) =>
        _core?.PostWebMessageAsJson(JsonSerializer.Serialize(obj));

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------
    private double GetScaling()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        return screen?.Scaling ?? 1.0;
    }

    private void PositionBottomRight()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen == null) return;
        var wa = screen.WorkingArea;
        double scaling = screen.Scaling;
        int margin = 16;
        Position = new PixelPoint(
            wa.X + wa.Width  - (int)(Width  * scaling) - margin,
            wa.Y + wa.Height - (int)(Height * scaling) - margin);
        _windowedPosition = Position;
    }

    private void SaveWindowState()
    {
        if (_settings == null) return;
        _settings.State.WindowedWidth  = _isFullscreen ? _windowedWidth  : Width;
        _settings.State.WindowedHeight = _isFullscreen ? _windowedHeight : Height;
        _settings.State.WindowX = _isFullscreen ? _windowedPosition.X : Position.X;
        _settings.State.WindowY = _isFullscreen ? _windowedPosition.Y : Position.Y;
        _settings.Save();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_audio != null) _audio.AudioFrameAvailable -= OnAudioFrame;
        base.OnClosed(e);
    }
}
