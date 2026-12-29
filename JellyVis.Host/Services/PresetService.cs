using System;
using System.IO;
using System.Collections.Generic; // FIXED: Added for List<> and Dictionary<>
using System.Text.Json;
using JellyVis.Host.Models;

namespace JellyVis.Host.Services;

public class PresetService
{
    private readonly string _presetPath;
    
    // Explicitly initialize to avoid null reference warnings in .NET 10
    public List<PresetModel> Presets { get; private set; } = new();

    public PresetService()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var dir = Path.Combine(appData, "JellyVis");

        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        _presetPath = Path.Combine(dir, "presets.json");

        if (!File.Exists(_presetPath))
        {
            CreateStarterPresets();
        }

        Load();
    }

    private void CreateStarterPresets()
    {
        var starter = new
        {
            presets = new List<PresetModel> // Explicit type for clarity
            {
                new PresetModel { Id = "_Geiss - Artifact 01", Name = "Artifact 01 (Geiss)" },
                new PresetModel { Id = "_Geiss - Desert Rose 2", Name = "Desert Rose 2 (Geiss)" },
                new PresetModel { Id = "_Mig_049", Name = "Mig 049" },
                new PresetModel { Id = "_Rovastar + Geiss - Hurricane Nightmare (Posterize Mix)", Name = "Hurricane Nightmare (Posterize Mix)" }
            }
        };

        var options = new JsonSerializerOptions { WriteIndented = true };
        var json = JsonSerializer.Serialize(starter, options);
        File.WriteAllText(_presetPath, json);
    }

    private void Load()
    {
        try 
        {
            var json = File.ReadAllText(_presetPath);
            // Deserialize into the wrapper object matching your JSON structure
            var root = JsonSerializer.Deserialize<Dictionary<string, List<PresetModel>>>(json);

            if (root != null && root.TryGetValue("presets", out var list))
            {
                Presets = list ?? new List<PresetModel>();
            }
        }
        catch (Exception)
        {
            // If the JSON is malformed, revert to an empty list or re-create starters
            Presets = new List<PresetModel>();
        }
    }
}
