using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using AvaloniaWebView;
using JellyVis.Host.Services;
using System;
using System.Collections.Generic;
using System.Windows.Input;
using Microsoft.Win32;

namespace JellyVis.Host;

public partial class App : Application
{
    public static readonly ICommand ToggleWindowCommand   = new RelayCommand(ToggleWindow);
    public static readonly ICommand SetSensitivityCommand = new RelayCommand(SetSensitivity);
    public static readonly ICommand SetCycleCommand       = new RelayCommand(SetCycle);
    public static readonly ICommand QuitCommand           = new RelayCommand(Quit);

    private static MainWindow? _mainWindow;
    private static System.Timers.Timer? _cycleTimer;
    private static TrayIcon? _trayIcon;
    private static AppSettings _settings = new();

    // Track menu items we need to update
    private static NativeMenuItem? _taskbarItem;
    private static readonly List<(NativeMenuItem item, double value)> _sensitivityItems = new();
    private static readonly List<(NativeMenuItem item, int value)>    _cycleItems       = new();

    // Glyphs
    private const string Active   = "◉ ";
    private const string Inactive = "○ ";

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void RegisterServices()
    {
        base.RegisterServices();
        AvaloniaWebViewBuilder.Initialize(default);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var settingsSvc = new SettingsService();
            _settings = settingsSvc.State;

            var presets  = new PresetService();
            _mainWindow  = new MainWindow(settingsSvc, presets);
            desktop.MainWindow = _mainWindow;
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // Apply persisted settings
            _mainWindow.ShowInTaskbar = _settings.ShowInTaskbar;
            // Last preset will be restored by MainWindow via SendSelectedPreset() on jsReady

            SetupTrayIcon();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static void SetupTrayIcon()
    {
        var menu = new NativeMenu();

        // Show / Hide
        var showHide = new NativeMenuItem("🎵  Show / Hide");
        showHide.Click += (_, _) => ToggleWindow(null);
        menu.Add(showHide);

        // Show in Taskbar
        _taskbarItem = new NativeMenuItem(TaskbarLabel());
        _taskbarItem.Click += (_, _) => ToggleTaskbar();
        menu.Add(_taskbarItem);

        menu.Add(new NativeMenuItemSeparator());

        // Sensitivity submenu
        var sensitivityMenu = new NativeMenu();
        var sensValues = new[] { ("Low", 0.3), ("Medium", 1.0), ("High", 2.0), ("Ultra", 4.0) };
        foreach (var (label, val) in sensValues)
        {
            var item = new NativeMenuItem(SensLabel(label, val, _settings.Sensitivity));
            var v = val;
            item.Click += (_, _) => SetSensitivity(v);
            sensitivityMenu.Add(item);
            _sensitivityItems.Add((item, val));
        }
        menu.Add(new NativeMenuItem("🎚️  Sensitivity") { Menu = sensitivityMenu });

        // Cycle submenu
        var cycleMenu = new NativeMenu();
        var cycleValues = new[] { ("Off", 0), ("30 sec", 30), ("1 min", 60), ("5 min", 300) };
        foreach (var (label, val) in cycleValues)
        {
            var item = new NativeMenuItem(CycleLabel(label, val, _settings.CycleSeconds));
            var v = val;
            item.Click += (_, _) => SetCycle(v);
            cycleMenu.Add(item);
            _cycleItems.Add((item, val));
        }
        menu.Add(new NativeMenuItem("🔄  Auto-cycle Presets") { Menu = cycleMenu });

        menu.Add(new NativeMenuItemSeparator());

        var startupItem = new NativeMenuItem(StartupLabel());
        startupItem.Click += (_, _) => ToggleStartup(startupItem);
        menu.Add(startupItem);

        menu.Add(new NativeMenuItemSeparator());

        var quit = new NativeMenuItem("✖  Quit");
        quit.Click += (_, _) => Quit(null);
        menu.Add(quit);

        _trayIcon = new TrayIcon
        {
            Icon        = new WindowIcon(System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "JellyVis.ico")),
            ToolTipText = "JellyVis",
            Menu        = menu,
            IsVisible   = true,
        };
        _trayIcon.Clicked += (_, _) => ToggleWindow(null);

        // Apply persisted sensitivity and cycle
        if (_settings.Sensitivity != 1.0) SetSensitivity(_settings.Sensitivity);
        if (_settings.CycleSeconds > 0)   StartCycleTimer(_settings.CycleSeconds);
    }

    // -------------------------------------------------------------------------
    // Label helpers
    // -------------------------------------------------------------------------
    private static string TaskbarLabel() =>
        _settings.ShowInTaskbar ? "📌  Taskbar: On" : "📌  Taskbar: Off";

    private static string SensLabel(string label, double val, double current) =>
        (Math.Abs(val - current) < 0.001 ? Active : Inactive) + label;

    private static string CycleLabel(string label, int val, int current) =>
        (val == current ? Active : Inactive) + label;

    private static void RefreshSensitivityGlyphs()
    {
        var labels = new[] { "Low", "Medium", "High", "Ultra" };
        for (int i = 0; i < _sensitivityItems.Count; i++)
            _sensitivityItems[i].item.Header = SensLabel(labels[i], _sensitivityItems[i].value, _settings.Sensitivity);
    }

    private static void RefreshCycleGlyphs()
    {
        var labels = new[] { "Off", "30 sec", "1 min", "5 min" };
        for (int i = 0; i < _cycleItems.Count; i++)
            _cycleItems[i].item.Header = CycleLabel(labels[i], _cycleItems[i].value, _settings.CycleSeconds);
    }

    // -------------------------------------------------------------------------
    // Actions
    // -------------------------------------------------------------------------
    private const string StartupKey = "JellyVis";

    private static bool IsStartupEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", false);
        return key?.GetValue(StartupKey) != null;
    }

    private static string StartupLabel() =>
        IsStartupEnabled() ? "🚀  Start with Windows: On" : "🚀  Start with Windows: Off";

    private static void ToggleStartup(NativeMenuItem item)
    {
        using var key = Registry.CurrentUser.OpenSubKey(
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", true);
        if (key == null) return;

        if (IsStartupEnabled())
        {
            key.DeleteValue(StartupKey, false);
        }
        else
        {
            var exe = System.Diagnostics.Process.GetCurrentProcess().MainModule?.FileName ?? "";
            key.SetValue(StartupKey, $"\"{exe}\"");
        }
        item.Header = StartupLabel();
    }

    private static void ToggleWindow(object? _)
    {
        if (_mainWindow == null) return;
        if (_mainWindow.IsWindowVisible())
            _mainWindow.MoveOffScreen();
        else
            _mainWindow.MoveOnScreen();
    }

    private static void ToggleTaskbar()
    {
        if (_mainWindow == null) return;
        _settings.ShowInTaskbar = !_settings.ShowInTaskbar;
        _mainWindow.ShowInTaskbar = _settings.ShowInTaskbar;
        if (_taskbarItem != null) _taskbarItem.Header = TaskbarLabel();
        PersistenceService.Save(_settings);
    }

    private static void SetSensitivity(object? param)
    {
        double val = param is string s
            ? double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)
            : (double)param!;
        SetSensitivity(val);
    }

    private static void SetSensitivity(double val)
    {
        _settings.Sensitivity = val;
        _mainWindow?.SetSensitivity(val);
        RefreshSensitivityGlyphs();
        PersistenceService.Save(_settings);
    }

    private static void SetCycle(object? param)
    {
        int val = param is string s ? int.Parse(s) : (int)param!;
        SetCycle(val);
    }

    private static void SetCycle(int seconds)
    {
        _settings.CycleSeconds = seconds;
        RefreshCycleGlyphs();
        PersistenceService.Save(_settings);
        StartCycleTimer(seconds);
    }

    private static void StartCycleTimer(int seconds)
    {
        _cycleTimer?.Stop();
        _cycleTimer?.Dispose();
        _cycleTimer = null;
        if (seconds <= 0) return;
        _cycleTimer = new System.Timers.Timer(seconds * 1000);
        _cycleTimer.Elapsed += (_, _) =>
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                _mainWindow?.SwitchToRandomPreset());
        _cycleTimer.AutoReset = true;
        _cycleTimer.Start();
    }

    private static void Quit(object? _)
    {
        _cycleTimer?.Stop();
        _trayIcon?.Dispose();
        if (Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            desktop.Shutdown();
    }
}

public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    public RelayCommand(Action<object?> execute) => _execute = execute;
    public event EventHandler? CanExecuteChanged { add { } remove { } }
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => _execute(parameter);
}
