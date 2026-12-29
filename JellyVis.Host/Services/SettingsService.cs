using System;
using System.IO;
using System.Text.Json;

namespace JellyVis.Host.Services;

public class AppSettings
{
    public double Sensitivity   { get; set; } = 1.0;
    public int    CycleSeconds  { get; set; } = 0;
    public bool   ShowInTaskbar { get; set; } = false;
    public string LastPresetId  { get; set; } = "";

    // Window state (used by MainWindow via SettingsService.State)
    public string SelectedPreset  { get; set; } = "";
    public double WindowedWidth   { get; set; } = 200;
    public double WindowedHeight  { get; set; } = 113;
    public int    WindowX         { get; set; } = 0;
    public int    WindowY         { get; set; } = 0;
}

public class PersistenceService
{
    private static readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "JellyVis", "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (!File.Exists(_path)) return new AppSettings();
            var json = File.ReadAllText(_path);
            return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
        }
        catch { return new AppSettings(); }
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(settings,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}

// Kept for MainWindow compatibility — wraps PersistenceService
public class SettingsService
{
    public AppSettings State { get; private set; } = PersistenceService.Load();
    public void Save() => PersistenceService.Save(State);
}
