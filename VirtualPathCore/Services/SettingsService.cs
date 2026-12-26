using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace VirtualPathCore.Services;

public class SettingsService
{
    private static readonly string DefaultSettingsFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "VirtualPathCore");

    private static readonly string DefaultSettingsFile = Path.Combine(DefaultSettingsFolder, "settings.json");

    private readonly string _settingsFolder;
    private readonly string _settingsFile;
    private AppSettings _settings = new();

    public AppSettings Settings => _settings;

    public SettingsService() : this(DefaultSettingsFile)
    {
    }

    /// <summary>Create a service backed by an explicit settings file (used by tests to avoid touching user settings).</summary>
    public SettingsService(string settingsFilePath)
    {
        _settingsFile = settingsFilePath;
        _settingsFolder = Path.GetDirectoryName(settingsFilePath) ?? DefaultSettingsFolder;
        Load();
    }

    public void Load()
    {
        try
        {
            if (File.Exists(_settingsFile))
            {
                string json = File.ReadAllText(_settingsFile);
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
            Directory.CreateDirectory(_settingsFolder);
            string json = JsonSerializer.Serialize(_settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFile, json);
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

    public string SettingsFilePath => _settingsFile;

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

    public float GetRenderScale() => Math.Clamp(_settings.RenderScale, GraphicsQuality.MinRenderScale, GraphicsQuality.MaxRenderScale);

    public void SetRenderScale(float scale)
    {
        _settings.RenderScale = Math.Clamp(scale, GraphicsQuality.MinRenderScale, GraphicsQuality.MaxRenderScale);
        Save();
    }

    public string GetShadowQuality() => GraphicsQuality.NormalizeShadowQuality(_settings.ShadowQuality);

    public void SetShadowQuality(string? quality)
    {
        _settings.ShadowQuality = GraphicsQuality.NormalizeShadowQuality(quality);
        Save();
    }

    public bool GetPostProcessing() => _settings.PostProcessing;

    public void SetPostProcessing(bool enabled)
    {
        _settings.PostProcessing = enabled;
        Save();
    }

    public bool GetProceduralDetail() => _settings.ProceduralDetail;

    public void SetProceduralDetail(bool enabled)
    {
        _settings.ProceduralDetail = enabled;
        Save();
    }

    public string GetGraphicsPreset() => GraphicsQuality.NormalizePreset(_settings.GraphicsPreset);

    public void SetGraphicsPreset(string? preset)
    {
        _settings.GraphicsPreset = GraphicsQuality.NormalizePreset(preset);
        Save();
    }

    /// <summary>Resolve the saved graphics preferences into a runtime render-quality state.</summary>
    public RenderQualityState GetRenderQuality()
        => RenderQualityState.FromSettings(GetProceduralDetail(), GetPostProcessing(), GetRenderScale(), GetShadowQuality());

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

    public void SaveGeneral(string language, int msaaSamples, bool showGrid, string? theme = null, int? autoSaveSeconds = null, float? defaultFov = null, bool? showRenderStats = null, string? lengthUnit = null,
        float? renderScale = null, string? shadowQuality = null, bool? postProcessing = null, bool? proceduralDetail = null, string? graphicsPreset = null)
    {
        if (lengthUnit != null)
            _settings.LengthUnit = lengthUnit == "m" ? "m" : "mm";
        if (renderScale.HasValue)
            _settings.RenderScale = Math.Clamp(renderScale.Value, GraphicsQuality.MinRenderScale, GraphicsQuality.MaxRenderScale);
        if (shadowQuality != null)
            _settings.ShadowQuality = GraphicsQuality.NormalizeShadowQuality(shadowQuality);
        if (postProcessing.HasValue)
            _settings.PostProcessing = postProcessing.Value;
        if (proceduralDetail.HasValue)
            _settings.ProceduralDetail = proceduralDetail.Value;
        if (graphicsPreset != null)
            _settings.GraphicsPreset = GraphicsQuality.NormalizePreset(graphicsPreset);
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

    /// <summary>Persist every workspace layout preference (panes, toolbar, sidebar sections, menu bar, active sidebar tab).</summary>
    public void SaveWorkspaceLayout(WorkspaceLayoutState layout, int activeSidebarTab)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _settings.ScenePaneOpen = layout.ScenePaneOpen;
        _settings.InspectorPaneOpen = layout.InspectorPaneOpen;
        _settings.ToolbarVisible = layout.ToolbarVisible;
        _settings.SceneSectionOpen = layout.SceneSectionOpen;
        _settings.SceneToolsOpen = layout.SceneToolsOpen;
        _settings.PlantTreeSectionOpen = layout.PlantTreeSectionOpen;
        _settings.PlantLibrarySectionOpen = layout.PlantLibrarySectionOpen;
        _settings.MenuBarCollapsed = layout.MenuBarCollapsed;
        _settings.SidebarWidth = WorkspaceLayoutState.ClampSidebarWidth(layout.SidebarWidthPreference);
        _settings.InspectorWidth = WorkspaceLayoutState.ClampInspectorWidth(layout.InspectorWidthPreference);
        _settings.ActiveSidebarTab = activeSidebarTab == 1 ? 1 : 0;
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
        _settings.ToolbarVisible = true;
        _settings.SceneSectionOpen = true;
        _settings.SceneToolsOpen = true;
        _settings.PlantTreeSectionOpen = true;
        _settings.PlantLibrarySectionOpen = true;
        _settings.MenuBarCollapsed = false;
        _settings.SidebarWidth = WorkspaceLayoutState.WideSidebarWidth;
        _settings.InspectorWidth = WorkspaceLayoutState.WideInspectorWidth;
        _settings.ActiveSidebarTab = 0;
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
    public float RenderScale { get; set; } = 1f;
    public string ShadowQuality { get; set; } = "Medium";
    public bool PostProcessing { get; set; } = true;
    public bool ProceduralDetail { get; set; } = true;
    public string GraphicsPreset { get; set; } = "High";

    public bool HasWindowLayout { get; set; }
    public double? WindowX { get; set; }
    public double? WindowY { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }
    public bool IsMaximized { get; set; } = true;
    public bool ScenePaneOpen { get; set; } = true;
    public bool InspectorPaneOpen { get; set; } = true;
    // Workspace layout preferences (added later; missing properties in older settings.json keep these defaults).
    public bool ToolbarVisible { get; set; } = true;
    public bool SceneSectionOpen { get; set; } = true;
    public bool SceneToolsOpen { get; set; } = true;
    public bool PlantTreeSectionOpen { get; set; } = true;
    public bool PlantLibrarySectionOpen { get; set; } = true;
    public bool MenuBarCollapsed { get; set; }
    public int ActiveSidebarTab { get; set; }
    // User-resized side panel widths (missing in older settings.json files → defaults 264 / 328).
    public double SidebarWidth { get; set; } = WorkspaceLayoutState.WideSidebarWidth;
    public double InspectorWidth { get; set; } = WorkspaceLayoutState.WideInspectorWidth;
}
