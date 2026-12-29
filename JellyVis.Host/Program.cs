using System;
using System.IO;
using Avalonia;
using Avalonia.WebView.Desktop;

namespace JellyVis.Host;

class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        string baseDir = AppContext.BaseDirectory;
        string logPath = Path.Combine(baseDir, "STARTUP_LOG.txt");

        try
        {
            File.WriteAllText(logPath, $"[JellyVis] App started at {DateTime.Now}\n");

            Environment.SetEnvironmentVariable("WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS",
                "--ignore-gpu-blocklist --enable-gpu-rasterization --enable-zero-copy --disk-cache-size=1 --disable-application-cache");

            // Always wipe the WebView2 cache on startup so HTML/JS changes are picked up
            string userDataFolder = Path.Combine(baseDir, "WebView_Data");
            if (Directory.Exists(userDataFolder))
            {
                try { Directory.Delete(userDataFolder, true); } catch { }
            }
            Directory.CreateDirectory(userDataFolder);
            Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", userDataFolder);

            File.AppendAllText(logPath, "[JellyVis] WebView Environment Ready.\n");

            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            string errorPath = Path.Combine(baseDir, "CRASH_LOG.txt");
            File.WriteAllText(errorPath, ex.ToString());
            Console.WriteLine($"[JellyVis] CRITICAL CRASH: {ex.Message}");
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace()
            .UseDesktopWebView();
}
