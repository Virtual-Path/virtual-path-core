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

    public void SaveGeneral(string language, int msaaSamples, bool showGrid)
    {
        _settings.Language = language == "zh-CN" ? "zh-CN" : "en-US";
        _settings.MsaaSamples = Math.Clamp(msaaSamples, 1, 16);
        _settings.ShowGridByDefault = showGrid;
        Save();
    }
}

public class AppSettings
{
    public string? LastProjectPath { get; set; }
    public List<string> RecentProjects { get; set; } = new();
    public int MsaaSamples { get; set; } = 4;
    public string Language { get; set; } = "en-US";
    public bool ShowGridByDefault { get; set; } = true;
}
