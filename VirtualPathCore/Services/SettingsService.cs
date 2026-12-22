using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VirtualPathCore.Services;

public class SettingsService
{
    private static readonly string SettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VirtualPathCore");

    private static readonly string SettingsFile = Path.Combine(SettingsFolder, "settings.json");

    private AppSettings _settings = new();

    public AppSettings Settings => _settings;

    public SettingsService()
    {
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(SettingsFile))
            {
                string json = File.ReadAllText(SettingsFile);
                _settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
                _settings.RecentProjects ??= new List<string>();
            }
            else
            {
                _settings = new AppSettings();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Settings load error: {ex.Message}");
            _settings = new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsFolder);
            string json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(SettingsFile, json);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Settings save error: {ex.Message}");
        }
    }

    public int GetMsaaSamples() => _settings.MsaaSamples;

    public void SetMsaaSamples(int samples)
    {
        _settings.MsaaSamples = Math.Clamp(samples, 1, 16);
        Save();
    }

    public void AddRecentProject(string path)
    {
        _settings.RecentProjects.Remove(path);
        _settings.RecentProjects.Insert(0, path);
        if (_settings.RecentProjects.Count > 10)
            _settings.RecentProjects.RemoveRange(10, _settings.RecentProjects.Count - 10);
        _settings.LastProjectPath = path;
        Save();
    }

    public string[] GetRecentProjects() => _settings.RecentProjects.ToArray();

    public string GetLanguage() => string.IsNullOrWhiteSpace(_settings.Language) ? "en-US" : _settings.Language;

    public void SetLanguage(string language)
    {
        _settings.Language = language == "zh-CN" ? "zh-CN" : "en-US";
        Save();
    }

    public bool GetShowGrid() => _settings.ShowGridByDefault;

    public void SetShowGrid(bool show)
    {
        _settings.ShowGridByDefault = show;
        Save();
    }

    public string SettingsFilePath => SettingsFile;

    public string GetTheme() => _settings.Theme is "Light" or "Dark" or "System" ? _settings.Theme : "System";

    public void SetTheme(string theme)
    {
        _settings.Theme = theme is "Light" or "Dark" ? theme : "System";
        Save();
    }

    public int GetAutoSaveSeconds() => Math.Clamp(_settings.AutoSaveSeconds, 0, 3600);

    public void SetAutoSaveSeconds(int seconds)
    {
        _settings.AutoSaveSeconds = Math.Clamp(seconds, 0, 3600);
        Save();
    }

    public const float MinFov = 20f;
    public const float MaxFov = 90f;
    public const float DefaultFovValue = 45f;

    /// <summary>Clamp a camera FOV to the supported range, falling back to 45° for invalid input.</summary>
    public static float ClampFov(float fov)
        => float.IsNaN(fov) || fov <= 0f ? DefaultFovValue : Math.Clamp(fov, MinFov, MaxFov);

    public float GetDefaultFov() => ClampFov(_settings.DefaultFov);

    public void SetDefaultFov(float fov)
    {
        _settings.DefaultFov = ClampFov(fov);
        Save();
    }

    public bool GetShowRenderStats() => _settings.ShowRenderStats;

    public void SetShowRenderStats(bool show)
    {
        _settings.ShowRenderStats = show;
        Save();
    }

    public float GetLensFocalLength() => Math.Clamp(_settings.LensFocalLength, 1f, 500f);

    public string GetLensSensor() => LensPresets.Find(_settings.LensSensor)?.Id ?? "1/1.8";

    public void SetLens(float focalLengthMm, string? sensorId)
    {
        _settings.LensFocalLength = Math.Clamp(focalLengthMm, 1f, 500f);
        _settings.LensSensor = LensPresets.Find(sensorId)?.Id ?? "1/1.8";
        Save();
    }

    public string GetLengthUnit() => _settings.LengthUnit == "m" ? "m" : "mm";

    public void SetLengthUnit(string unit)
    {
        _settings.LengthUnit = unit == "m" ? "m" : "mm";
        Save();
    }

    public void SaveGeneral(string language, int msaaSamples, bool showGrid, string? theme = null, int? autoSaveSeconds = null, float? defaultFov = null, bool? showRenderStats = null, string? lengthUnit = null)
    {
        if (lengthUnit != null)
            _settings.LengthUnit = lengthUnit == "m" ? "m" : "mm";
        _settings.Language = language == "zh-CN" ? "zh-CN" : "en-US";
        _settings.MsaaSamples = Math.Clamp(msaaSamples, 1, 16);
        _settings.ShowGridByDefault = showGrid;
        if (theme != null)
            _settings.Theme = theme is "Light" or "Dark" ? theme : "System";
        if (autoSaveSeconds.HasValue)
            _settings.AutoSaveSeconds = Math.Clamp(autoSaveSeconds.Value, 0, 3600);
        if (defaultFov.HasValue)
            _settings.DefaultFov = ClampFov(defaultFov.Value);
        if (showRenderStats.HasValue)
            _settings.ShowRenderStats = showRenderStats.Value;
        Save();
    }

    public void ResetAll()
    {
        _settings = new AppSettings();
        Save();
    }

    public void SaveWindowLayout(double x, double y, double width, double height, bool isMaximized, bool scenePaneOpen, bool inspectorPaneOpen)
    {
        _settings.WindowX = x;
        _settings.WindowY = y;
        _settings.WindowWidth = width;
        _settings.WindowHeight = height;
        _settings.IsMaximized = isMaximized;
        _settings.ScenePaneOpen = scenePaneOpen;
        _settings.InspectorPaneOpen = inspectorPaneOpen;
        _settings.HasWindowLayout = true;
        Save();
    }

    public void ResetWindowLayout()
    {
        _settings.HasWindowLayout = false;
        _settings.WindowX = null;
        _settings.WindowY = null;
        _settings.WindowWidth = null;
        _settings.WindowHeight = null;
        _settings.IsMaximized = true;
        _settings.ScenePaneOpen = true;
        _settings.InspectorPaneOpen = true;
        Save();
    }

    public AppSettings Current => _settings;
}

public class AppSettings
{
    public string? LastProjectPath { get; set; }
    public List<string> RecentProjects { get; set; } = new();
    public int MsaaSamples { get; set; } = 4;
    public string Language { get; set; } = "en-US";
    public bool ShowGridByDefault { get; set; } = true;
    public string Theme { get; set; } = "System";
    public int AutoSaveSeconds { get; set; } = 0;
    public float DefaultFov { get; set; } = 45f;
    public bool ShowRenderStats { get; set; } = true;
    public string LengthUnit { get; set; } = "mm";
    public float LensFocalLength { get; set; } = 6.5f;
    public string LensSensor { get; set; } = "1/1.8";

    public bool HasWindowLayout { get; set; }
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool IsMaximized { get; set; } = true;
    public bool ScenePaneOpen { get; set; } = true;
    public bool InspectorPaneOpen { get; set; } = true;
}
