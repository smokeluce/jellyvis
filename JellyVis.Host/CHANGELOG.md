# JellyVis Changelog

## [0.1.0] - 2026-03-06

### Initial Release

JellyVis is a lightweight, always-on-top Milkdrop-style music visualizer for Windows, built on Avalonia UI, WebView2, and Butterchurn. It lives in your system tray and reacts to whatever audio is playing on your system.

---

### Core Architecture

- **Avalonia 11 + WebView2** host window — borderless, topmost, no title bar
- **WebView.Avalonia** (community package) replacing the paid Accelerate WebView — resolved silent license key failures that prevented the window from rendering
- **Butterchurn** WebGL visualizer running inside WebView2, fed real-time audio data from the host process
- **NAudio WASAPI loopback capture** — captures system audio output device with no extra configuration
- Single-file JS architecture (`visualizer.js`, `index.html`) served via WebView2 virtual host mapping (`jellyvis.local`)

---

### Audio Pipeline

- WASAPI loopback capture via `WasapiLoopbackCapture` — captures all system audio output
- FFT computed via `NAudio.Dsp.FastFourierTransform` with Hann windowing — 1024-point transform
- Per-frame peak normalization — loudest bin always maps to 1.0 before JS receives data
- Time-domain waveform (PCM) sent alongside FFT for Butterchurn beat detection
- JS `ScriptProcessor` node feeds PCM wave data into Butterchurn's internal `AudioContext` via `connectAudio()` — the correct Butterchurn API rather than manual `render({audioData})` calls
- Log-scale FFT mapping in JS spreads dynamic range across full 0–255 Uint8Array expected by Butterchurn
- Sensitivity multiplier applied to PCM amplitude before feeding the analyser node

---

### Visualizer

- **Butterchurn** + **butterchurnPresets** loaded from local Assets — no CDN dependency
- Preset list sourced from `PresetService` (`%AppData%\JellyVis\presets.json`) with 4 starter presets
- Preset name fades out after 2.5 seconds with a 1.5s CSS opacity transition
- Right-click → random preset
- Double-click → toggle fullscreen (saves and restores windowed size/position)

---

### Window & Interaction

- Borderless, always-on-top, no system decorations
- Default size: 200×113px (exact 16:9)
- JS-side drag and resize — all pointer events handled in `visualizer.js` since WebView2 HWND captures input before Avalonia sees it
- Left-click drag → move window
- Edge/corner resize with 8px hit zones and directional cursors (minimum 160×90)
- Window positioned bottom-right on first launch (16px margin)
- Hide/show moves window to −32000,−32000 offscreen rather than calling `Hide()` — keeps WebView2 context alive and rendering

---

### System Tray

- Tray icon using `JellyVis.ico` — click to show/hide
- **Show / Hide** — toggles window visibility
- **Show in Taskbar** — toggles taskbar presence (off by default)
- **🎚️ Sensitivity** submenu: Low (0.3×), Medium (1×), High (2×), Ultra (4×) — with ◉/○ glyphs indicating active selection
- **🔄 Auto-cycle Presets** submenu: Off, 30s, 1min, 5min — with ◉/○ glyphs
- **🚀 Start with Windows** — writes/removes `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Run\JellyVis`, no admin rights required
- **✖ Quit** — explicit shutdown, app does not exit on window close

---

### Persistence

- Settings saved to `%AppData%\JellyVis\settings.json`
- Persisted: sensitivity, cycle interval, taskbar visibility, last preset, window size, window position
- Window size and position restored on next launch
- Last preset restored on next launch via `jsReady` handshake

---

### Technical Discoveries & Hard-Won Fixes

- **WebView.Avalonia requires XAML declaration** — `<wv:WebView x:Name="MainWebView" />` must exist in AXAML; dynamic code-behind creation silently fails (`WebViewCreated` never fires)
- **`chrome.webview.postMessage` requires `JSON.stringify()`** — passing a raw JS object causes `[object Object] is not valid JSON` on the C# receive side
- **WebView2 caches aggressively** — solved with `--disk-cache-size=1` browser argument, `Cache-Control` headers on `NavigationStarting`, and a build timestamp query string on all JS asset URLs (`?v=timestamp`)
- **`jsReady` handshake** — JS polls until `chrome.webview` is available then signals C#; C# has a 1-second fallback timer in case the signal is delayed
- **Compositor timeout** (`ICompositor5.RequestCommitAsync timed out`) caused by combining `TransparencyLevelHint`, `ExtendClientAreaToDecorationsHint`, and WebView2 — resolved by removing all transparency hints
- **Rounded corners** — DWM `DWMWA_WINDOW_CORNER_PREFERENCE` P/Invoke does not apply to WebView2 HWND child windows even on Windows 11 build 26200; deferred for a future release
- **Audio race condition** — C# was sending `setPreset` on `DOMContentLoaded` before JS `init()` had populated `allPresets`; fixed with `jsReady` signal and `pendingPresetId` queue in JS
- **Butterchurn audio API** — `render({audioData: ...})` with manual arrays does not reliably drive visualizations; correct approach is `connectAudio(analyserNode)` using a `ScriptProcessor` fed with PCM data from the C# audio pipeline

---

### Known Limitations

- Rounded window corners not currently achievable with WebView2 hosted in a decoration-less Avalonia window
- Window transparency (acrylic/blur) deferred — causes Avalonia compositor instability when combined with WebView2
- DevTools accessible via F12 in debug builds (intentional for development)
- Preset library limited to 4 starter presets — full Butterchurn preset browser planned

---

### Dependencies

| Package | Version | Purpose |
|---|---|---|
| Avalonia | 11.2.3 | UI framework |
| WebView.Avalonia | 11.0.0.1 | WebView2 community wrapper |
| WebView.Avalonia.Desktop | 11.0.0.1 | Desktop WebView2 init |
| NAudio | 2.2.1 | WASAPI audio capture + FFT |
| Microsoft Edge WebView2 Runtime | — | Required on target machine |
| Butterchurn | 2.x (bundled) | WebGL visualizer |
| butterchurnPresets | 2.x (bundled) | Milkdrop preset library |

