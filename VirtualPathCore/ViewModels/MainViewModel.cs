using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Graph;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;

namespace VirtualPathCore.ViewModels;

public partial class MainViewModel : ViewModelBase, IDisposable
{
    private static LocalizationService L => LocalizationService.Instance;

    private readonly SceneService _sceneService = null!;
    private bool _disposed;
    private string _projectFilePath = "";
    private bool _isModified;
    private bool _suppressDirty;
    private bool _updatingLight;
    private readonly List<SceneObjectViewModel> _selectedObjects = new();
    private bool _syncingAnimationTime;
    private DispatcherTimer? _playbackTimer;
    private DispatcherTimer? _autoSaveTimer;
    private float _lastUnitScale = UnitService.Scale;
    private VisualScriptRuntime? _scriptRuntime;

    private static string AutoSavePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VirtualPathCore", "autosave.vpproj");

    /// <summary>Raised when the camera should frame a world-space point.</summary>
    public event Action<Vector3D<float>>? FrameRequested;

    /// <summary>Raised when the camera should return to its default pose.</summary>
    public event Action? ResetCameraRequested;

    /// <summary>
    /// Set by MainView: captures the current depth buffer and camera intrinsics. The capture marshals to the
    /// render thread (where the OpenGL context is current) and completes with null when no frame is available.
    /// </summary>
    public Func<Task<CameraCapture?>>? CaptureFrameProvider { get; set; }

    /// <summary>Raised after an industrial scene has been generated so the viewport can frame it.</summary>
    public event Action<SceneCameraPreset>? IndustrialSceneGenerated;

    /// <summary>Raised when a command wants the viewport camera to move to a pose (e.g. "Fit Plant in View").</summary>
    public event Action<SceneCameraPreset>? CameraPoseRequested;

    private IndustrialSceneType _currentSceneType = IndustrialSceneType.InspectionLine;
    private int _currentSceneSeed = 42;
    private int _currentWorkpieceCount = 8;
    private bool _currentIncludeDefects = true;

    /// <summary>Build a procedural industrial scene into the editor and frame it with the matching camera preset.</summary>
    public void GenerateIndustrialScene(IndustrialSceneOptions options)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        if (IsPlaybackMode) IsPlaybackMode = false;
        var before = _sceneService.SceneObjects.ToList();
        var beforeLighting = ReplaceSceneCommand.CloneLighting(_sceneService.Scene.Lighting);
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            IndustrialSceneGenerator.Build(_sceneService, options);
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
        }
        var afterLighting = ReplaceSceneCommand.CloneLighting(_sceneService.Scene.Lighting);
        _currentSceneType = options.SceneType;
        _currentSceneSeed = options.Seed;
        _currentWorkpieceCount = options.WorkpieceCount;
        _currentIncludeDefects = options.IncludeDefects;
        StopScriptPlayback();
        IsAnimating = false;
        _syncingAnimationTime = true;
        AnimationTime = 0;
        _syncingAnimationTime = false;
        _sceneService.Animation?.Seek(0);
        ClearMeasurementState();
        ClearInterferenceResults();
        SetSelection(Array.Empty<SceneObjectViewModel>());
        RefreshKeyframes();
        var after = _sceneService.SceneObjects.ToList();
        UndoRedoManager.Instance.Clear();
        if (wasRecording)
        {
            UndoRedoManager.Instance.Record(new ReplaceSceneCommand(_sceneService, "Generate industrial scene", before, after, OnSceneReplaced, beforeLighting, afterLighting));
        }
        RefreshPlantVisualization();
        IndustrialSceneGenerated?.Invoke(IndustrialSceneGenerator.GetCameraPreset(options.SceneType));
        IsModified = true;
        CameraInfo = string.Format(L["VmGeneratedScene"], options.SceneType, _sceneService.SceneObjects.Count, options.Seed);
    }

    private void OnSceneReplaced()
    {
        if (IsPlaybackMode) IsPlaybackMode = false;
        StopScriptPlayback();
        ClearMeasurementState();
        ClearInterferenceResults();
        SetSelection(Array.Empty<SceneObjectViewModel>());
        RefreshKeyframes();
        if (!string.IsNullOrWhiteSpace(SearchFilter))
            ApplySearchFilter();
        RefreshPlantVisualization();
        _sceneService.Invalidate();
    }

    public SceneService SceneService => _sceneService;

    public ObservableCollection<SceneObjectViewModel> SceneObjects => _sceneService.SceneObjects;

    [ObservableProperty]
    private SceneObjectViewModel? _selectedObject;

    [ObservableProperty]
    private int _msaaSamples = App.SettingsService?.GetMsaaSamples() ?? 4;

    /// <summary>Default vertical FOV (degrees) used when the viewport camera is created.</summary>
    [ObservableProperty]
    private float _defaultFov = App.SettingsService?.GetDefaultFov() ?? SettingsService.DefaultFovValue;

    /// <summary>Show the viewport render stats overlay (FPS, draw calls, triangles, vertices).</summary>
    [ObservableProperty]
    private bool _showRenderStats = App.SettingsService?.GetShowRenderStats() ?? true;

    /// <summary>Internal render resolution multiplier (0.5–1.5) from the graphics settings.</summary>
    [ObservableProperty]
    private float _renderScale = App.SettingsService?.GetRenderScale() ?? 1f;

    /// <summary>Shadow map quality: Off, Low (512), Medium (1024) or High (2048).</summary>
    [ObservableProperty]
    private string _shadowQuality = App.SettingsService?.GetShadowQuality() ?? GraphicsQuality.DefaultShadowQuality;

    /// <summary>Bloom + vignette presentation pass in the desktop renderer.</summary>
    [ObservableProperty]
    private bool _postProcessingEnabled = App.SettingsService?.GetPostProcessing() ?? true;

    /// <summary>World-space procedural surface detail (brushed metal, floor joints, cardboard…).</summary>
    [ObservableProperty]
    private bool _proceduralDetailEnabled = App.SettingsService?.GetProceduralDetail() ?? true;

    /// <summary>Detected or chosen graphics quality preset (Performance / Balanced / High / Ultra / Custom).</summary>
    [ObservableProperty]
    private string _graphicsPreset = App.SettingsService?.GetGraphicsPreset() ?? GraphicsQuality.DefaultPreset;

    [ObservableProperty]
    private string _renderStatsText = "";

    public int[] MsaaOptions { get; } = { 1, 2, 4, 8, 16 };

    public bool HasSelectedObject => SelectedObject != null;
    public bool HasNoSelectedObject => SelectedObject == null;

    // Grid settings
    [ObservableProperty]
    private bool _showGrid = App.SettingsService?.GetShowGrid() ?? true;

    // Camera settings
    [ObservableProperty]
    private string _cameraInfo = "";

    /// <summary>Hide the status-bar message pill when there is no message (avoids an empty grey chip).</summary>
    public bool HasCameraInfo => !string.IsNullOrWhiteSpace(CameraInfo);

    partial void OnCameraInfoChanged(string value) => OnPropertyChanged(nameof(HasCameraInfo));

    // Viewport toggles
    [ObservableProperty]
    private bool _showTopView;

    [ObservableProperty]
    private bool _showFrontView;

    [ObservableProperty]
    private bool _showRightView;

    // Gizmo mode / orientation / snapping
    [ObservableProperty]
    private GizmoMode _gizmoMode = GizmoMode.Translate;

    [ObservableProperty]
    private GizmoSpace _gizmoSpace = GizmoSpace.World;

    [ObservableProperty]
    private bool _gizmoSnapEnabled;

    public string GizmoSpaceLabel => L[GizmoSpace == GizmoSpace.World ? "GizmoSpaceWorld" : "GizmoSpaceLocal"];

    // Scene tree search
    [ObservableProperty]
    private string _searchFilter = "";

    // Undo/Redo
    [ObservableProperty]
    private bool _canUndo;

    [ObservableProperty]
    private bool _canRedo;

    // Animation
    [ObservableProperty]
    private bool _isAnimating;

    [ObservableProperty]
    private double _animationTime;

    [ObservableProperty]
    private bool _isTimelineVisible;

    [ObservableProperty]
    private int _autoSaveSeconds = App.SettingsService?.GetAutoSaveSeconds() ?? 0;

    public ObservableCollection<KeyframeEntry> SelectedKeyframes { get; } = new();
    public ObservableCollection<RecentProjectEntry> RecentProjects { get; } = new();
    public double TimelineDuration => 10.0;
    public bool CanPlay => !IsAnimating;
    public bool CanPause => IsAnimating;
    public bool HasSearchFilter => !string.IsNullOrEmpty(SearchFilter);
    public bool HasMultipleSelection => _selectedObjects.Count > 1;
    public bool HasRecentProjects => RecentProjects.Count > 0;
    public bool HasNoSearchResults { get; private set; }
    public int SelectionCount => _selectedObjects.Count;
    public bool IsMoveMode => GizmoMode == GizmoMode.Translate;
    public bool IsRotateMode => GizmoMode == GizmoMode.Rotate;
    public bool IsScaleMode => GizmoMode == GizmoMode.Scale;
    public IReadOnlyList<SceneObjectViewModel> SelectedObjects => _selectedObjects;
    public IReadOnlyList<double> KeyframeTimes => SelectedKeyframes.Select(k => k.Time).ToArray();

    partial void OnIsAnimatingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanPause));
        // The 30 Hz mirror timer only runs while the animation plays: an always-on timer would wake the UI
        // thread 30 times a second even in an idle editor. Dispose() stops it for good.
        if (_disposed || _playbackTimer == null) return;
        if (value) _playbackTimer.Start();
        else _playbackTimer.Stop();
    }

    partial void OnAutoSaveSecondsChanged(int value)
    {
        RestartAutoSaveTimer();
    }

    // Light properties for selected light
    [ObservableProperty]
    private float _lightIntensity = 1.0f;

    [ObservableProperty]
    private float _lightR = 1.0f;

    [ObservableProperty]
    private float _lightG = 1.0f;

    [ObservableProperty]
    private float _lightB = 1.0f;

    public bool IsModified
    {
        get => _isModified;
        set
        {
            if (SetProperty(ref _isModified, value))
            {
                OnPropertyChanged(nameof(IsModified));
                OnPropertyChanged(nameof(Title));
            }
        }
    }

    public string Title => string.IsNullOrEmpty(_projectFilePath)
        ? $"{L["AppTitle"]} - {L["VmUntitled"]}{(_isModified ? " *" : "")}"
        : $"{L["AppTitle"]} - {Path.GetFileName(_projectFilePath)}{(_isModified ? " *" : "")}";

    public MainViewModel(SceneService sceneService)
    {
        _sceneService = sceneService;
        ApplyRenderQuality();
        _sceneService.Scene.PropertyChanged += OnScenePropertyChanged;
        _sceneService.SceneChanged += OnSceneChanged;
        UndoRedoManager.Instance.StateChanged += OnUndoStateChanged;
        UndoRedoManager.Instance.RecordingEnabled = true;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        UnitService.Changed += OnUnitChanged;
        // Default array spacing is 0.5 m along X, expressed in the active display unit.
        ArraySpacingX = UnitService.ToDisplay(0.5f);
        _sectionOffsetDisplay = UnitService.ToDisplay(0.5f);
        _interferenceClearanceDisplay = UnitService.ToDisplay(0.005f);
        _lastUnitScale = UnitService.Scale;
        OnUnitChanged();
        ApplySectionPlane();
        OnUndoStateChanged();
        RefreshRecentProjects();
        RefreshKeyframes();
        InitializePlant();
        InitializePlayback();
        _playbackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _playbackTimer.Tick += (_, _) =>
        {
            if (!IsAnimating) return;
            var anim = _sceneService.Animation;
            if (anim == null) return;
            _syncingAnimationTime = true;
            AnimationTime = anim.CurrentTime;
            _syncingAnimationTime = false;
        };
        // Started on demand by OnIsAnimatingChanged (play) and stopped on pause / stop / dispose.
        RestartAutoSaveTimer();
    }

    /// <summary>
    /// Release every timer, static/singleton event subscription and child view model owned by this editor.
    /// Called when the main window closes so a discarded view model is not kept alive by
    /// <see cref="UndoRedoManager"/>, <see cref="LocalizationService"/>, <see cref="UnitService"/> or the
    /// playback clock, and so no autosave/animation timer keeps ticking after the window is gone.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _playbackTimer?.Stop();
        _autoSaveTimer?.Stop();
        _sceneService.Scene.PropertyChanged -= OnScenePropertyChanged;
        _sceneService.SceneChanged -= OnSceneChanged;
        UndoRedoManager.Instance.StateChanged -= OnUndoStateChanged;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        UnitService.Changed -= OnUnitChanged;
        if (Plant != null)
        {
            Plant.PlantChanged -= OnPlantChanged;
            Plant.SelectionChanged -= OnPlantSelectionChanged;
        }
        if (Playback != null)
        {
            Playback.FrameChanged -= OnPlaybackFrameChanged;
            Playback.StateChanged -= OnPlaybackStateChanged;
            Playback.Dispose();
        }
        CaptureFrameProvider = null;
        GC.SuppressFinalize(this);
    }

    private void RestartAutoSaveTimer()
    {
        if (_autoSaveTimer == null)
        {
            _autoSaveTimer = new DispatcherTimer();
            _autoSaveTimer.Tick += (_, _) => PerformAutoSave();
        }
        _autoSaveTimer.Stop();
        if (AutoSaveSeconds > 0)
        {
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(AutoSaveSeconds);
            _autoSaveTimer.Start();
        }
    }

    private void PerformAutoSave()
    {
        if (!IsModified) return;
        var roots = SceneRootsForSave();
        if (roots.Count == 0 && Plant?.Plant == null) return;
        try
        {
            bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
            UndoRedoManager.Instance.RecordingEnabled = false;
            try
            {
                ProjectService.Save(AutoSavePath, roots, _sceneService.Animation,
                    Path.GetFileNameWithoutExtension(AutoSavePath), MeasurementDataSnapshot(), SceneGraph, LogicGraph,
                    _sceneService.Scene.Lighting, Plant?.Plant);
            }
            finally
            {
                UndoRedoManager.Instance.RecordingEnabled = wasRecording;
            }
            CameraInfo = string.Format(L["StatusAutoSaved"], DateTime.Now.ToString("HH:mm:ss"));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MainViewModel] Auto-save failed: {ex.Message}");
        }
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(GizmoSpaceLabel));
        OnPropertyChanged(nameof(ParametricHeader));
        foreach (var entry in Measurements)
            entry.RefreshLabel();
        UpdateMeasureHint();
        RefreshKeyframes();
        RefreshInterferenceResults();
        Playback.RefreshLocalizedText();
    }

    private void OnUnitChanged()
    {
        float scale = UnitService.Scale;
        float ratio = _lastUnitScale > 1e-6f ? scale / _lastUnitScale : 1f;
        if (MathF.Abs(ratio - 1f) > 1e-6f)
        {
            ArraySpacingX = MathF.Round(ArraySpacingX * ratio, 4);
            ArraySpacingY = MathF.Round(ArraySpacingY * ratio, 4);
            ArraySpacingZ = MathF.Round(ArraySpacingZ * ratio, 4);
            SectionOffsetDisplay = MathF.Round(SectionOffsetDisplay * ratio, 4);
            InterferenceClearanceDisplay = MathF.Round(InterferenceClearanceDisplay * ratio, 4);
        }
        _lastUnitScale = scale;
        OnPropertyChanged(nameof(LengthUnit));
        OnPropertyChanged(nameof(UnitSuffix));
        OnPropertyChanged(nameof(PositionMinDisplay));
        OnPropertyChanged(nameof(PositionMaxDisplay));
        OnPropertyChanged(nameof(LengthIncrement));
        OnPropertyChanged(nameof(ParametricHeader));
        SelectedObject?.RefreshUnits();
        foreach (var entry in Measurements)
            entry.RefreshLabel();
        UpdateMeasureHint();
        RefreshInterferenceResults();
    }

    /// <summary>Slider range for position inputs in the active display unit (±100 m).</summary>
    public float PositionMinDisplay => -100f * UnitService.Scale;

    /// <summary>Slider range for position inputs in the active display unit (±100 m).</summary>
    public float PositionMaxDisplay => 100f * UnitService.Scale;

    /// <summary>Step used by length NumericBoxes in the active display unit (1 mm or 1 cm).</summary>
    public float LengthIncrement => UnitService.Scale >= 1000f ? 1f : 0.01f;

    public string ParametricHeader => string.Format(L["GroupParameters"], UnitService.Unit);

    private void OnSceneChanged()
    {
        if (!_suppressDirty)
            IsModified = true;
    }

    private void OnUndoStateChanged()
    {
        CanUndo = UndoRedoManager.Instance.CanUndo;
        CanRedo = UndoRedoManager.Instance.CanRedo;
        OnPropertyChanged(nameof(CanUndoEditing));
        OnPropertyChanged(nameof(CanRedoEditing));
    }

    partial void OnSelectedObjectChanged(SceneObjectViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedObject));
        OnPropertyChanged(nameof(HasNoSelectedObject));
        if (value != null)
            ClearPlantStationSelectionIfNeeded();
        NotifyPlantDerivedState();
        NotifyEditingCommandState();
        UpdateLightProperties();
        _sceneService.SelectedObject = value;
        RefreshKeyframes();
        if (value?.IsLight == true)
            InspectorTab = 1;
    }

    // Inspector tabs: 0 = Object (transform/size/parameters), 1 = Look (material/albedo/light), 2 = Arrange.
    [ObservableProperty]
    private int _inspectorTab;

    public bool IsInspectorObjectTab => InspectorTab == 0;
    public bool IsInspectorAppearanceTab => InspectorTab == 1;
    public bool IsInspectorArrangeTab => InspectorTab == 2;

    public void SetInspectorTab(int tab) => InspectorTab = Math.Clamp(tab, 0, 2);

    partial void OnInspectorTabChanged(int value)
    {
        OnPropertyChanged(nameof(IsInspectorObjectTab));
        OnPropertyChanged(nameof(IsInspectorAppearanceTab));
        OnPropertyChanged(nameof(IsInspectorArrangeTab));
        OnPropertyChanged(nameof(ShowEmptyState));
    }

    partial void OnShowGridChanged(bool value)
    {
        _sceneService.Scene.ShowGrid = value;
    }

    partial void OnShowTopViewChanged(bool value) => _sceneService.Scene.ShowTopView = value;
    partial void OnShowFrontViewChanged(bool value) => _sceneService.Scene.ShowFrontView = value;
    partial void OnShowRightViewChanged(bool value) => _sceneService.Scene.ShowRightView = value;

    partial void OnMsaaSamplesChanged(int value)
    {
        App.SettingsService?.SetMsaaSamples(value);
        _sceneService.Invalidate();
        SyncGraphicsPreset();
    }

    partial void OnRenderScaleChanged(float value)
    {
        float clamped = Math.Clamp(value, GraphicsQuality.MinRenderScale, GraphicsQuality.MaxRenderScale);
        if (MathF.Abs(clamped - value) > 1e-4f)
        {
            RenderScale = clamped;
            return;
        }
        App.SettingsService?.SetRenderScale(clamped);
        ApplyRenderQuality();
        SyncGraphicsPreset();
    }

    partial void OnShadowQualityChanged(string value)
    {
        string normalized = GraphicsQuality.NormalizeShadowQuality(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            ShadowQuality = normalized;
            return;
        }
        App.SettingsService?.SetShadowQuality(normalized);
        ApplyRenderQuality();
        SyncGraphicsPreset();
    }

    partial void OnPostProcessingEnabledChanged(bool value)
    {
        App.SettingsService?.SetPostProcessing(value);
        ApplyRenderQuality();
        SyncGraphicsPreset();
    }

    partial void OnProceduralDetailEnabledChanged(bool value)
    {
        App.SettingsService?.SetProceduralDetail(value);
        ApplyRenderQuality();
        SyncGraphicsPreset();
    }

    partial void OnGraphicsPresetChanged(string value)
    {
        string normalized = GraphicsQuality.NormalizePreset(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            GraphicsPreset = normalized;
            return;
        }
        App.SettingsService?.SetGraphicsPreset(normalized);
    }

    private void ApplyRenderQuality()
    {
        _sceneService.RenderQuality = RenderQualityState.FromSettings(
            ProceduralDetailEnabled, PostProcessingEnabled, RenderScale, ShadowQuality);
    }

    private void SyncGraphicsPreset()
    {
        string detected = GraphicsQuality.DetectPreset(
            RenderScale, MsaaSamples, ShadowQuality, PostProcessingEnabled, ProceduralDetailEnabled);
        if (!string.Equals(GraphicsPreset, detected, StringComparison.Ordinal))
            GraphicsPreset = detected;
    }

    partial void OnDefaultFovChanged(float value)
    {
        float clamped = SettingsService.ClampFov(value);
        if (MathF.Abs(clamped - value) > 1e-4f)
        {
            DefaultFov = clamped;
            return;
        }
        App.SettingsService?.SetDefaultFov(clamped);
    }

    partial void OnShowRenderStatsChanged(bool value)
    {
        App.SettingsService?.SetShowRenderStats(value);
    }

    partial void OnLightIntensityChanged(float value) => ApplyLightChanges();
    partial void OnLightRChanged(float value) => ApplyLightChanges();
    partial void OnLightGChanged(float value) => ApplyLightChanges();
    partial void OnLightBChanged(float value) => ApplyLightChanges();

    private void ApplyLightChanges()
    {
        if (_updatingLight)
            return;

        var light = SelectedObject?.SceneObject.GetCustomProperty<Light>("Light");
        if (light == null)
            return;

        var oldIntensity = light.Intensity;
        var oldColor = light.Color;
        var newColor = new Vector3D<float>(LightR, LightG, LightB);

        light.Intensity = LightIntensity;
        light.Color = newColor;
        _sceneService.Invalidate();
        IsModified = true;

        if (UndoRedoManager.Instance.RecordingEnabled)
        {
            UndoRedoManager.Instance.Record(new LightChangeCommand(
                light, oldIntensity, oldColor, LightIntensity, newColor));
        }
    }

    [RelayCommand]
    private void ToggleTopView() => ShowTopView = !ShowTopView;
    [RelayCommand]
    private void ToggleFrontView() => ShowFrontView = !ShowFrontView;
    [RelayCommand]
    private void ToggleRightView() => ShowRightView = !ShowRightView;
    [RelayCommand]
    private void ToggleShowGrid() => ShowGrid = !ShowGrid;
    [RelayCommand]
    private void ToggleRenderStats() => ShowRenderStats = !ShowRenderStats;

    partial void OnSearchFilterChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    private void OnScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Scene.ShowGrid))
            ShowGrid = _sceneService.Scene.ShowGrid;
    }

    private void ApplySearchFilter()
    {
        bool anyVisible = false;
        foreach (var vm in _sceneService.SceneObjects)
            anyVisible |= ApplyFilterToItem(vm, ancestorMatches: false);
        HasNoSearchResults = !string.IsNullOrWhiteSpace(SearchFilter) && !anyVisible;
        OnPropertyChanged(nameof(HasNoSearchResults));
    }

    private double[] _positionKeyframeTimes = Array.Empty<double>();
    private double[] _rotationKeyframeTimes = Array.Empty<double>();
    private double[] _scaleKeyframeTimes = Array.Empty<double>();

    public IReadOnlyList<double> PositionKeyframeTimes => _positionKeyframeTimes;
    public IReadOnlyList<double> RotationKeyframeTimes => _rotationKeyframeTimes;
    public IReadOnlyList<double> ScaleKeyframeTimes => _scaleKeyframeTimes;

    public IReadOnlyList<EasingOption> EasingOptions { get; } = new[]
    {
        new EasingOption(EasingMode.Linear, "EaseLinear"),
        new EasingOption(EasingMode.EaseIn, "EaseIn"),
        new EasingOption(EasingMode.EaseOut, "EaseOut"),
        new EasingOption(EasingMode.EaseInOut, "EaseInOut"),
        new EasingOption(EasingMode.Step, "EaseStep")
    };

    private void RefreshKeyframes()
    {
        SelectedKeyframes.Clear();
        var anim = _sceneService.Animation;
        var obj = SelectedObject?.SceneObject;
        if (anim != null && obj != null)
        {
            foreach (var key in anim.GetKeyframes(obj))
                SelectedKeyframes.Add(new KeyframeEntry(key.Time, key.Easing, EasingOptions));
            _positionKeyframeTimes = anim.GetChannelKeyframes(obj, AnimationChannel.Position);
            _rotationKeyframeTimes = anim.GetChannelKeyframes(obj, AnimationChannel.Rotation);
            _scaleKeyframeTimes = anim.GetChannelKeyframes(obj, AnimationChannel.Scale);
        }
        else
        {
            _positionKeyframeTimes = Array.Empty<double>();
            _rotationKeyframeTimes = Array.Empty<double>();
            _scaleKeyframeTimes = Array.Empty<double>();
        }
        OnPropertyChanged(nameof(KeyframeTimes));
        OnPropertyChanged(nameof(PositionKeyframeTimes));
        OnPropertyChanged(nameof(RotationKeyframeTimes));
        OnPropertyChanged(nameof(ScaleKeyframeTimes));
        OnPropertyChanged(nameof(HasSelectedKeyframes));
    }

    public bool HasSelectedKeyframes => SelectedKeyframes.Count > 0;

    [RelayCommand]
    private void DeleteKeyframe(KeyframeEntry? entry)
    {
        if (entry == null || SelectedObject == null || _sceneService.Animation == null) return;
        _sceneService.Animation.RemoveKeyframe(SelectedObject.SceneObject, entry.Time);
        RefreshKeyframes();
        _sceneService.Invalidate();
        _sceneService.InvalidateRenderCache();
        IsModified = true;
    }

    [RelayCommand]
    private void JumpToKeyframe(KeyframeEntry? entry)
    {
        if (entry != null) AnimationTime = entry.Time;
    }

    /// <summary>Move the keyframe at <paramref name="oldTime"/> to <paramref name="newTime"/> (timeline drag).</summary>
    public void MoveKeyframe(double oldTime, double newTime)
    {
        if (SelectedObject == null || _sceneService.Animation == null) return;
        if (!_sceneService.Animation.MoveKeyframe(SelectedObject.SceneObject, oldTime, newTime)) return;
        RefreshKeyframes();
        _sceneService.Animation.Seek(AnimationTime);
        _sceneService.Invalidate();
        _sceneService.InvalidateRenderCache();
        IsModified = true;
    }

    /// <summary>Change the easing curve of a keyframe from the timeline list.</summary>
    public void SetKeyframeEasing(KeyframeEntry entry, EasingMode easing)
    {
        if (SelectedObject == null || _sceneService.Animation == null || entry.Easing == easing) return;
        if (!_sceneService.Animation.SetKeyframeEasing(SelectedObject.SceneObject, entry.Time, easing)) return;
        entry.Easing = easing;
        _sceneService.Animation.Seek(AnimationTime);
        _sceneService.Invalidate();
        _sceneService.InvalidateRenderCache();
        IsModified = true;
    }

    private void RefreshRecentProjects()
    {
        RecentProjects.Clear();
        if (App.SettingsService != null)
        {
            foreach (var path in App.SettingsService.GetRecentProjects())
            {
                if (!string.IsNullOrWhiteSpace(path))
                    RecentProjects.Add(new RecentProjectEntry(path));
            }
        }
        OnPropertyChanged(nameof(HasRecentProjects));
    }

    [RelayCommand]
    private async Task OpenRecent(RecentProjectEntry? entry)
    {
        if (entry != null)
            await OpenProjectFromPathAsync(entry.FullPath);
    }

    public async Task OpenProjectFromPathAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            await ShowErrorAsync(L["ErrOpenProjectFailed"], path);
            return;
        }
        if (!await ConfirmDiscardChangesAsync()) return;
        await LoadProjectAsync(path);
    }

    /// <summary>Handle one or more files dropped onto the window: project, model, Scenario JSON or CAD files.</summary>
    public async Task HandleDroppedFilesAsync(IEnumerable<string> paths)
    {
        var files = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (files.Count == 0) return;
        // A project file replaces the whole workspace, so only the first dropped project is opened.
        var project = files.FirstOrDefault(p => string.Equals(Path.GetExtension(p), ".vpproj", StringComparison.OrdinalIgnoreCase));
        if (project != null)
        {
            await OpenProjectFromPathAsync(project);
            return;
        }
        foreach (var path in files)
            await HandleDroppedFileAsync(path);
    }

    public async Task HandleDroppedFileAsync(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".vpproj")
        {
            await OpenProjectFromPathAsync(path);
            return;
        }
        // Editing drops are ignored while simulation playback pauses editing.
        if (IsPlaybackMode) return;
        if (ext is ".gltf" or ".glb" or ".stl" or ".obj")
            await ImportModelPathAsync(path);
        else if (ext == ".json")
            await GenerateScenarioSceneFromPathAsync(path);
        else if (ext is ".dxf" or ".dwg" or ".step" or ".stp" or ".ifc")
            await ShowCadImportAsync(path);
        else
            await ShowMessageAsync(L["DlgDropFile"], string.Format(L["VmDropUnsupported"], Path.GetFileName(path)), AppDialogKind.Warning);
    }

    private bool ApplyFilterToItem(SceneObjectViewModel vm, bool ancestorMatches)
    {
        bool selfMatches = string.IsNullOrWhiteSpace(SearchFilter)
                           || vm.Name.Contains(SearchFilter, StringComparison.OrdinalIgnoreCase);

        bool childMatches = false;
        foreach (var child in vm.Children)
            childMatches |= ApplyFilterToItem(child, ancestorMatches || selfMatches);

        bool visible = ancestorMatches || selfMatches || childMatches;
        vm.IsVisibleInTree = visible;
        return visible;
    }

    private void UpdateLightProperties()
    {
        var lightObj = SelectedObject?.SceneObject;
        var light = lightObj?.GetCustomProperty<Light>("Light");
        _updatingLight = true;
        try
        {
            if (light == null)
            {
                LightIntensity = 1;
                LightR = 1;
                LightG = 1;
                LightB = 1;
                return;
            }

            LightIntensity = light.Intensity;
            LightR = light.Color.X;
            LightG = light.Color.Y;
            LightB = light.Color.Z;
        }
        finally
        {
            _updatingLight = false;
        }
    }

    public void SetSelectedObject(SceneObjectViewModel? vm)
    {
        SelectedObject = vm;
        _sceneService.SelectedObject = vm;
        SetSelection(vm == null ? Array.Empty<SceneObjectViewModel>() : new[] { vm }, updateSelectedObject: false);
    }

    public void SetSelection(IEnumerable<SceneObjectViewModel> items, bool updateSelectedObject = true)
    {
        var distinct = items.Where(i => i != null).Distinct().ToList();
        _selectedObjects.Clear();
        _selectedObjects.AddRange(distinct);
        if (updateSelectedObject)
        {
            var primary = distinct.Count > 0 ? distinct[^1] : null;
            if (!ReferenceEquals(SelectedObject, primary))
                SelectedObject = primary;
            _sceneService.SelectedObject = primary;
            // Clicking the already-selected scene object again should still bring the object inspector back.
            if (primary != null)
                ClearPlantStationSelectionIfNeeded();
        }
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(SelectedObjects));
        OnPropertyChanged(nameof(HasMultipleSelection));
        OnPropertyChanged(nameof(CanAlign));
        OnPropertyChanged(nameof(CanDistribute));
        OnPropertyChanged(nameof(ShowEmptyState));
        NotifyEditingCommandState();
    }

    private SceneObjectViewModel AddWithUndo(SceneObjectViewModel vm)
    {
        UndoRedoManager.Instance.Execute(new AddObjectCommand(_sceneService, vm));
        SetSelectedObject(vm);
        if (!string.IsNullOrWhiteSpace(SearchFilter))
            ApplySearchFilter();
        return vm;
    }

    [RelayCommand]
    private void AddCube() => AddWithUndo(SceneObjectViewModel.CreateCube($"Cube {_sceneService.SceneObjects.Count + 1}"));

    [RelayCommand]
    private void AddSphere() => AddWithUndo(SceneObjectViewModel.CreateSphere($"Sphere {_sceneService.SceneObjects.Count + 1}"));

    [RelayCommand]
    private void AddCylinder() => AddWithUndo(SceneObjectViewModel.CreateCylinder($"Cylinder {_sceneService.SceneObjects.Count + 1}"));

    [RelayCommand]
    private void AddCone() => AddWithUndo(SceneObjectViewModel.CreateCone($"Cone {_sceneService.SceneObjects.Count + 1}"));

    [RelayCommand]
    private void AddTorus() => AddWithUndo(SceneObjectViewModel.CreateTorus($"Torus {_sceneService.SceneObjects.Count + 1}"));

    [RelayCommand]
    private void AddDirectionalLight()
    {
        var light = new DirectionalLight
        {
            Name = "Directional Light",
            Direction = new Vector3D<float>(0.5f, -0.8f, 0.6f)
        };
        var obj = new SceneObject { Name = light.Name };
        obj.SetCustomProperty("Light", light);
        AddWithUndo(new SceneObjectViewModel(obj));
    }

    [RelayCommand]
    private void AddPointLight()
    {
        var light = new PointLight
        {
            Name = "Point Light",
            Position = new Vector3D<float>(0, 3, 0)
        };
        var obj = new SceneObject
        {
            Name = light.Name
        };
        obj.Transform.Position = light.Position;
        obj.SetCustomProperty("Light", light);
        AddWithUndo(new SceneObjectViewModel(obj));
    }

    // ---------- Edit menu enablement & routing ----------

    /// <summary>Undo is available in the Edit menu only while editing is enabled and the undo stack has entries.</summary>
    public bool CanUndoEditing => CanUndo && IsEditingEnabled;

    /// <summary>Redo is available in the Edit menu only while editing is enabled and the redo stack has entries.</summary>
    public bool CanRedoEditing => CanRedo && IsEditingEnabled;

    /// <summary>Duplicate is available while editing is enabled and something is selected.</summary>
    public bool CanDuplicateSelection => IsEditingEnabled && (SelectedObject != null || _selectedObjects.Count > 0);

    /// <summary>
    /// Delete (Edit menu) is available while editing is enabled and either a plant node is selected on the
    /// Plant tab or a scene object is selected.
    /// </summary>
    public bool CanDeleteSelection => ResolveDeleteTarget() != DeleteTarget.None;

    private DeleteTarget ResolveDeleteTarget()
    {
        bool plantContext = IsPlantSidebarTab && Plant?.SelectedNode != null;
        return KeyboardShortcutPolicy.ResolveDeleteTarget(
            IsPlaybackMode,
            plantContext,
            Plant?.CanDeleteSelected == true,
            SelectedObject != null || _selectedObjects.Count > 0);
    }

    private void NotifyEditingCommandState()
    {
        OnPropertyChanged(nameof(CanUndoEditing));
        OnPropertyChanged(nameof(CanRedoEditing));
        OnPropertyChanged(nameof(CanDuplicateSelection));
        OnPropertyChanged(nameof(CanDeleteSelection));
        DeleteSelectionCommand.NotifyCanExecuteChanged();
    }

    /// <summary>
    /// Edit → Delete: removes the selected plant node while the Plant tab is active, otherwise the selected
    /// scene objects. The Delete key uses the same routing rule (see <see cref="KeyboardShortcutPolicy"/>).
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanDeleteSelection))]
    private void DeleteSelection()
    {
        if (IsPlaybackMode) return;
        if (ResolveDeleteTarget() == DeleteTarget.PlantNode)
        {
            Plant.DeleteSelectedNodeCommand.Execute(null);
            return;
        }
        DeleteSelected();
    }

    [RelayCommand]
    private void DeleteSelected()
    {
        if (IsPlaybackMode) return;
        var targets = _selectedObjects.Count > 0
            ? _selectedObjects.ToList()
            : (SelectedObject != null ? new List<SceneObjectViewModel> { SelectedObject } : new List<SceneObjectViewModel>());
        if (targets.Count == 0) return;

        foreach (var target in targets)
            UndoRedoManager.Instance.Execute(new DeleteObjectCommand(_sceneService, target));
        SetSelectedObject(null);
    }

    [RelayCommand]
    private void DuplicateSelected()
    {
        if (IsPlaybackMode) return;
        var targets = _selectedObjects.Count > 0
            ? _selectedObjects.ToList()
            : (SelectedObject != null ? new List<SceneObjectViewModel> { SelectedObject } : new List<SceneObjectViewModel>());
        if (targets.Count == 0) return;

        var clones = new List<SceneObjectViewModel>();
        foreach (var target in targets)
        {
            var clone = target.Clone();
            UndoRedoManager.Instance.Execute(new AddObjectCommand(_sceneService, clone));
            clones.Add(clone);
        }
        SetSelection(clones);
        if (!string.IsNullOrWhiteSpace(SearchFilter))
            ApplySearchFilter();
    }

    [RelayCommand]
    private void ToggleSelectedVisibility()
    {
        var targets = _selectedObjects.Count > 0
            ? _selectedObjects.ToList()
            : (SelectedObject != null ? new List<SceneObjectViewModel> { SelectedObject } : new List<SceneObjectViewModel>());
        if (targets.Count == 0) return;
        bool anyVisible = targets.Any(t => t.IsVisible);
        foreach (var target in targets)
            target.IsVisible = !anyVisible;
        IsModified = true;
    }

    [RelayCommand]
    private void DetachSelected()
    {
        var targets = _selectedObjects.Count > 0
            ? _selectedObjects.ToList()
            : (SelectedObject != null ? new List<SceneObjectViewModel> { SelectedObject } : new List<SceneObjectViewModel>());
        foreach (var target in targets)
        {
            if (target.Parent != null)
            {
                _sceneService.ReparentObject(target, null);
                IsModified = true;
            }
        }
    }

    // ======================= CAD: parametric primitives =======================

    private int NextObjectIndex() => _sceneService.SceneObjects.Count + 1;

    [RelayCommand]
    private void AddParametricBox() => AddWithUndo(SceneObjectViewModel.CreateParametric($"Box {NextObjectIndex()}", ParametricPrimitive.CreateBox()));

    [RelayCommand]
    private void AddParametricCylinder() => AddWithUndo(SceneObjectViewModel.CreateParametric($"Cylinder {NextObjectIndex()}", ParametricPrimitive.CreateCylinder()));

    [RelayCommand]
    private void AddParametricTube() => AddWithUndo(SceneObjectViewModel.CreateParametric($"Tube {NextObjectIndex()}", ParametricPrimitive.CreateTube()));

    [RelayCommand]
    private void AddParametricPrism() => AddWithUndo(SceneObjectViewModel.CreateParametric($"Prism {NextObjectIndex()}", ParametricPrimitive.CreatePrism()));

    // ======================= CAD: size / placement =======================

    public bool CanAlign => _selectedObjects.Count >= 2;
    public bool CanDistribute => _selectedObjects.Count >= 3;

    private static bool IsZero(Vector3D<float> v)
        => MathF.Abs(v.X) < 1e-7f && MathF.Abs(v.Y) < 1e-7f && MathF.Abs(v.Z) < 1e-7f;

    private List<SceneObjectViewModel> OperationTargets()
    {
        var targets = _selectedObjects.Count > 0
            ? _selectedObjects.Distinct().ToList()
            : (SelectedObject != null ? new List<SceneObjectViewModel> { SelectedObject } : new List<SceneObjectViewModel>());
        var set = new HashSet<SceneObjectViewModel>(targets);
        return targets.Where(t => !HasAncestorIn(t, set)).ToList();
    }

    private static bool HasAncestorIn(SceneObjectViewModel vm, HashSet<SceneObjectViewModel> set)
    {
        for (var p = vm.Parent; p != null; p = p.Parent)
            if (set.Contains(p)) return true;
        return false;
    }

    /// <summary>Apply world-space translations to objects as one undoable step.</summary>
    public bool ApplyWorldOffsets(IReadOnlyDictionary<SceneObjectViewModel, Vector3D<float>> offsets, string description)
    {
        var commands = new List<IUndoableCommand>();
        foreach (var pair in offsets)
        {
            var vm = pair.Key;
            if (IsZero(pair.Value)) continue;
            var t = vm.SceneObject.Transform;
            var newLocal = vm.LocalPositionForWorld(vm.WorldPosition + pair.Value);
            if (IsZero(newLocal - t.Position)) continue;
            commands.Add(new TransformChangeCommand(vm.SceneObject, t.Position, newLocal, t.Rotation, t.Rotation, t.Scale, t.Scale));
        }
        if (commands.Count == 0) return false;

        UndoRedoManager.Instance.Execute(commands.Count == 1 ? commands[0] : new CompositeCommand(description, commands));
        foreach (var vm in offsets.Keys)
            vm.Refresh();
        _sceneService.InvalidateRenderCache();
        _sceneService.Invalidate();
        IsModified = true;
        return true;
    }

    [RelayCommand]
    private void DropToFloor()
    {
        var offsets = new Dictionary<SceneObjectViewModel, Vector3D<float>>();
        foreach (var target in OperationTargets())
        {
            if (target.WorldBounds is { } bounds)
                offsets[target] = CadPlacement.FloorOffset(bounds);
        }
        if (ApplyWorldOffsets(offsets, "Drop to floor"))
            CameraInfo = string.Format(L["VmDroppedToFloor"], offsets.Count, UnitService.Unit);
    }

    [RelayCommand]
    private void CenterOnOrigin()
    {
        var targets = OperationTargets();
        var bounds = new List<Bounds3>();
        foreach (var t in targets)
            if (t.WorldBounds is { } b) bounds.Add(b);
        if (bounds.Count == 0) return;
        var offset = CadPlacement.CenterXzOffset(CadPlacement.Union(bounds));
        var offsets = new Dictionary<SceneObjectViewModel, Vector3D<float>>();
        foreach (var t in targets)
            if (t.WorldBounds != null) offsets[t] = offset;
        if (ApplyWorldOffsets(offsets, "Center on origin"))
            CameraInfo = L["VmCentered"];
    }

    [RelayCommand]
    private void AlignObjects(string? spec)
    {
        if (string.IsNullOrEmpty(spec) || spec.Length < 4) return;
        int axis = spec[0] switch { 'X' => 0, 'Y' => 1, 'Z' => 2, _ => -1 };
        if (axis < 0) return;
        var edge = spec.Substring(1) switch
        {
            "Min" => AlignEdge.Min,
            "Max" => AlignEdge.Max,
            _ => AlignEdge.Center
        };
        var bounds = new Dictionary<SceneObjectViewModel, Bounds3>();
        foreach (var t in OperationTargets())
            if (t.WorldBounds is { } b) bounds[t] = b;
        if (bounds.Count < 2) return;
        var union = CadPlacement.Union(bounds.Values.ToList());
        var offsets = bounds.ToDictionary(p => p.Key, p => CadPlacement.AlignOffset(p.Value, union, axis, edge));
        if (ApplyWorldOffsets(offsets, "Align objects"))
            CameraInfo = string.Format(L["VmAligned"], bounds.Count);
    }

    [RelayCommand]
    private void DistributeObjects(string? axisSpec)
    {
        int axis = (axisSpec ?? "").ToUpperInvariant() switch { "X" => 0, "Y" => 1, "Z" => 2, _ => -1 };
        if (axis < 0) return;
        var targets = new List<SceneObjectViewModel>();
        var bounds = new List<Bounds3>();
        foreach (var t in OperationTargets())
        {
            if (t.WorldBounds is { } b)
            {
                targets.Add(t);
                bounds.Add(b);
            }
        }
        if (targets.Count < 3) return;
        var offsetsArray = CadPlacement.DistributeOffsets(bounds, axis);
        var offsets = new Dictionary<SceneObjectViewModel, Vector3D<float>>();
        for (int i = 0; i < targets.Count; i++)
            offsets[targets[i]] = offsetsArray[i];
        if (ApplyWorldOffsets(offsets, "Distribute objects"))
            CameraInfo = string.Format(L["VmDistributed"], targets.Count);
    }

    // ======================= CAD: linear / circular arrays =======================

    [ObservableProperty]
    private float _arrayCount = 3f;

    [ObservableProperty]
    private float _arraySpacingX;

    [ObservableProperty]
    private float _arraySpacingY;

    [ObservableProperty]
    private float _arraySpacingZ;

    [ObservableProperty]
    private float _arrayTotalAngle = 360f;

    [ObservableProperty]
    private int _arrayAxisIndex = 1;

    public string[] ArrayAxisNames { get; } = { "X", "Y", "Z" };

    private void CreateArrayClones(Vector3D<float>[] offsets, bool circular, int axis, float[] angles, string description)
    {
        var targets = OperationTargets();
        if (targets.Count == 0 || offsets.Length == 0) return;

        var created = new List<SceneObjectViewModel>();
        var commands = new List<IUndoableCommand>();
        var axisUnit = CadArrayMath.AxisUnit(axis);
        foreach (var source in targets)
        {
            var basePos = source.WorldPosition;
            var baseRot = source.WorldRotation;
            for (int i = 0; i < offsets.Length; i++)
            {
                var clone = source.Clone();
                clone.Name = $"{source.Name}_{i + 1}";
                Vector3D<float> newPos;
                Quaternion<float> newRot;
                if (circular)
                {
                    float angle = angles[i];
                    newPos = CadArrayMath.RotateAroundAxis(basePos, axis, angle);
                    // The world-space sweep rotation is applied after the object's own rotation.
                    newRot = Quaternion<float>.CreateFromAxisAngle(axisUnit, angle) * baseRot;
                }
                else
                {
                    newPos = basePos + offsets[i];
                    newRot = baseRot;
                }
                // Array copies are added as scene roots, so the target transform is world-space.
                clone.SceneObject.Transform.Position = newPos;
                clone.SceneObject.Transform.Rotation = newRot;
                commands.Add(new AddObjectCommand(_sceneService, clone));
                created.Add(clone);
            }
        }
        if (commands.Count == 0) return;

        UndoRedoManager.Instance.Execute(new CompositeCommand(description, commands));
        SetSelection(created);
        RefreshKeyframes();
        if (!string.IsNullOrWhiteSpace(SearchFilter))
            ApplySearchFilter();
        IsModified = true;
        CameraInfo = string.Format(L["VmArrayCreated"], created.Count + targets.Count);
    }

    [RelayCommand]
    private void CreateLinearArray()
    {
        int count = Math.Clamp((int)MathF.Round(ArrayCount), 2, CadArrayMath.MaxInstances);
        var spacing = new Vector3D<float>(
            UnitService.FromDisplay(ArraySpacingX), UnitService.FromDisplay(ArraySpacingY), UnitService.FromDisplay(ArraySpacingZ));
        if (IsZero(spacing))
        {
            CameraInfo = L["VmArrayZeroSpacing"];
            return;
        }
        var offsets = CadArrayMath.LinearOffsets(count, spacing);
        CreateArrayClones(offsets, circular: false, 0, Array.Empty<float>(), "Linear array");
    }

    [RelayCommand]
    private void CreateCircularArray()
    {
        int count = Math.Clamp((int)MathF.Round(ArrayCount), 2, CadArrayMath.MaxInstances);
        int axis = Math.Clamp(ArrayAxisIndex, 0, 2);
        float total = MathF.Abs(ArrayTotalAngle) < 1e-3f ? 360f : ArrayTotalAngle;
        var angles = CadArrayMath.CircularCopyAngles(count, total);
        if (angles.Length == 0) return;
        CreateArrayClones(new Vector3D<float>[angles.Length], circular: true, axis, angles, "Circular array");
    }

    // ======================= Measurement tool =======================

    public ObservableCollection<MeasurementEntry> Measurements { get; } = new();
    public bool HasMeasurements => Measurements.Count > 0;
    public bool HasPendingMeasurement => _sceneService.Measurements.HasPending;
    public bool ShowMeasureCard => IsMeasureMode || HasMeasurements;
    public bool ShowEmptyState => HasNoSelectedObject && !HasSelectedStation && !ShowMeasureCard && !IsInspectorArrangeTab;

    [ObservableProperty]
    private bool _isMeasureMode;

    [ObservableProperty]
    private string _measureHint = "";

    partial void OnIsMeasureModeChanged(bool value)
    {
        if (!value)
            CancelMeasurePending();
        UpdateMeasureHint();
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        if (value)
            InspectorTab = 2;
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void ToggleMeasureMode() => IsMeasureMode = !IsMeasureMode;

    [RelayCommand]
    private void CancelMeasure()
    {
        if (HasPendingMeasurement)
        {
            CancelMeasurePending();
            return;
        }
        if (IsMeasureMode)
            IsMeasureMode = false;
    }

    private void CancelMeasurePending()
    {
        _sceneService.Measurements.SetPending(null, null);
        OnPropertyChanged(nameof(HasPendingMeasurement));
        UpdateMeasureHint();
    }

    /// <summary>Update the live second-point preview while the cursor moves in measure mode.</summary>
    public void PreviewMeasurePoint(Vector3D<float>? point, SnapKind? snapKind)
    {
        if (!IsMeasureMode) return;
        _sceneService.Measurements.SetPreview(point);
        UpdateMeasureHint(snapKind);
    }

    /// <summary>Handle a snapped viewport click in measure mode. Returns true when a measurement was completed.</summary>
    public bool CommitMeasurePoint(Vector3D<float> point, SnapKind snapKind)
    {
        if (!IsMeasureMode) return false;
        var overlay = _sceneService.Measurements;
        if (!overlay.HasPending)
        {
            overlay.SetPending(point, point);
            OnPropertyChanged(nameof(HasPendingMeasurement));
            UpdateMeasureHint(snapKind);
            return false;
        }

        var start = overlay.PendingA!.Value;
        var entry = new MeasurementEntry(start, point);
        Measurements.Add(entry);
        overlay.Add(new MeasurementData(start, point));
        OnPropertyChanged(nameof(HasMeasurements));
        OnPropertyChanged(nameof(HasPendingMeasurement));
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateMeasureHint(snapKind);
        IsModified = true;
        return true;
    }

    [RelayCommand]
    private void DeleteMeasurement(MeasurementEntry? entry)
    {
        if (entry == null || !Measurements.Remove(entry)) return;
        SyncMeasurementOverlay();
        OnPropertyChanged(nameof(HasMeasurements));
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateMeasureHint();
        IsModified = true;
    }

    [RelayCommand]
    private void ClearMeasurements()
    {
        if (Measurements.Count == 0 && !HasPendingMeasurement) return;
        Measurements.Clear();
        _sceneService.Measurements.SetAll(Array.Empty<MeasurementData>());
        OnPropertyChanged(nameof(HasMeasurements));
        OnPropertyChanged(nameof(HasPendingMeasurement));
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateMeasureHint();
        IsModified = true;
    }

    private void SyncMeasurementOverlay()
        => _sceneService.Measurements.SetAll(Measurements.Select(m => new MeasurementData(m.A, m.B)).ToList());

    private void ClearMeasurementState()
    {
        if (Measurements.Count > 0)
            Measurements.Clear();
        _sceneService.Measurements.SetAll(Array.Empty<MeasurementData>());
        OnPropertyChanged(nameof(HasMeasurements));
        OnPropertyChanged(nameof(HasPendingMeasurement));
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateMeasureHint();
    }

    private void RestoreMeasurements(IReadOnlyList<ProjectMeasurementData> data)
    {
        Measurements.Clear();
        var segments = new List<MeasurementData>();
        foreach (var item in data)
        {
            if (item?.A == null || item.B == null || item.A.Length < 3 || item.B.Length < 3) continue;
            var a = new Vector3D<float>(item.A[0], item.A[1], item.A[2]);
            var b = new Vector3D<float>(item.B[0], item.B[1], item.B[2]);
            Measurements.Add(new MeasurementEntry(a, b));
            segments.Add(new MeasurementData(a, b));
        }
        _sceneService.Measurements.SetAll(segments);
        OnPropertyChanged(nameof(HasMeasurements));
        OnPropertyChanged(nameof(HasPendingMeasurement));
        OnPropertyChanged(nameof(ShowMeasureCard));
        OnPropertyChanged(nameof(ShowEmptyState));
        UpdateMeasureHint();
    }

    private void UpdateMeasureHint(SnapKind? hoverKind = null)
    {
        if (!IsMeasureMode)
        {
            MeasureHint = "";
            return;
        }
        string baseText = _sceneService.Measurements.HasPending ? L["MeasureHintSecond"] : L["MeasureHintFirst"];
        MeasureHint = hoverKind.HasValue ? string.Format(L["MeasureHintSnap"], baseText, SnapLabel(hoverKind.Value)) : baseText;
    }

    private static string SnapLabel(SnapKind kind) => LocalizationService.Instance[kind switch
    {
        SnapKind.Vertex => "SnapVertex",
        SnapKind.EdgeMidpoint => "SnapEdgeMidpoint",
        SnapKind.FaceCenter => "SnapFaceCenter",
        SnapKind.Ground => "SnapGround",
        _ => "SnapSurface"
    }];

    [RelayCommand]
    private async Task SelectAlbedoMap()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null || SelectedObject == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgSelectAlbedo"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtImages"]) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.tga" } } }
        });

        if (files.Count > 0)
        {
            SelectedObject.AlbedoMapPath = files[0].Path.LocalPath;
            IsModified = true;
        }
    }

    [RelayCommand]
    private async Task SelectNormalMap()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null || SelectedObject == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgSelectNormal"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtImages"]) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.tga" } } }
        });

        if (files.Count > 0)
        {
            SelectedObject.NormalMapPath = files[0].Path.LocalPath;
            IsModified = true;
        }
    }

    [RelayCommand]
    private void FrameSelected()
    {
        if (_sceneService.SelectedObject == null)
            return;

        var world = _sceneService.SelectedObject.SceneObject.Transform.WorldMatrix;
        var pos = new Vector3D<float>(world.M41, world.M42, world.M43);
        if (FrameRequested != null)
        {
            FrameRequested.Invoke(pos);
        }
        else if (_sceneService.Scene.MainCamera is Camera camera)
        {
            camera.LookAt(pos);
        }

        CameraInfo = string.Format(L["VmFramed"], _sceneService.SelectedObject.Name);
    }

    [RelayCommand]
    private void ResetCamera()
    {
        if (ResetCameraRequested != null)
        {
            ResetCameraRequested.Invoke();
        }
        else if (_sceneService.Scene.MainCamera is Camera camera)
        {
            camera.Reset();
        }

        CameraInfo = L["VmCameraReset"];
    }

    [RelayCommand]
    private void AddKeyframe()
    {
        if (IsPlaybackMode || SelectedObject == null) return;
        _sceneService.Animation ??= new AnimationService();
        _sceneService.Animation.AddKeyframe(
            SelectedObject.SceneObject,
            AnimationTime,
            SelectedObject.SceneObject.Transform.Position,
            SelectedObject.SceneObject.Transform.Rotation,
            SelectedObject.SceneObject.Transform.Scale);
        _sceneService.Invalidate();
        _sceneService.InvalidateRenderCache();
        IsModified = true;
        RefreshKeyframes();
    }

    private void AddChannelKey(AnimationChannel channel)
    {
        if (IsPlaybackMode || SelectedObject == null) return;
        _sceneService.Animation ??= new AnimationService();
        var t = SelectedObject.SceneObject.Transform;
        _sceneService.Animation.AddChannelKeyframe(
            SelectedObject.SceneObject, channel, AnimationTime, t.Position, t.Rotation, t.Scale);
        _sceneService.Invalidate();
        _sceneService.InvalidateRenderCache();
        IsModified = true;
        RefreshKeyframes();
    }

    [RelayCommand]
    private void AddPositionKeyframe() => AddChannelKey(AnimationChannel.Position);

    [RelayCommand]
    private void AddRotationKeyframe() => AddChannelKey(AnimationChannel.Rotation);

    [RelayCommand]
    private void AddScaleKeyframe() => AddChannelKey(AnimationChannel.Scale);

    [RelayCommand]
    private void PlayAnimation()
    {
        if (IsPlaybackMode) return;
        _sceneService.Animation ??= new AnimationService();
        _sceneService.Animation.Seek(AnimationTime);
        _sceneService.Animation.Play();
        StartScriptRuntimeIfNeeded();
        IsAnimating = true;
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void PauseAnimation()
    {
        _sceneService.Animation?.Pause();
        _scriptRuntime?.Pause();
        IsAnimating = false;
    }

    [RelayCommand]
    private void StopAnimation()
    {
        _sceneService.Animation?.Stop();
        StopScriptPlayback();
        SelectedObject?.Refresh();
        IsAnimating = false;
        _syncingAnimationTime = true;
        AnimationTime = 0;
        _syncingAnimationTime = false;
        _sceneService.Animation?.Seek(0);
        _sceneService.Invalidate();
    }

    // ======================= CAD inspection, dimensions, parts & BOM =======================

    public string LengthUnit => UnitService.Unit;
    public string UnitSuffix => " " + UnitService.Unit;
    public string[] SectionAxisNames { get; } = { "X", "Y", "Z" };

    [ObservableProperty]
    private bool _sectionPlaneEnabled;

    [ObservableProperty]
    private int _sectionAxisIndex = 1;

    [ObservableProperty]
    private float _sectionOffsetDisplay;

    [ObservableProperty]
    private bool _sectionFlip;

    partial void OnSectionPlaneEnabledChanged(bool value)
    {
        ApplySectionPlane();
        if (value)
            InspectorTab = 2;
    }

    partial void OnSectionAxisIndexChanged(int value) => ApplySectionPlane();
    partial void OnSectionOffsetDisplayChanged(float value) => ApplySectionPlane();
    partial void OnSectionFlipChanged(bool value) => ApplySectionPlane();

    private void ApplySectionPlane()
    {
        _sceneService.SectionPlane = new SectionPlaneState(
            SectionPlaneEnabled,
            Math.Clamp(SectionAxisIndex, 0, 2),
            UnitService.FromDisplay(SectionOffsetDisplay),
            SectionFlip);
    }

    [RelayCommand]
    private void ToggleSectionPlane() => SectionPlaneEnabled = !SectionPlaneEnabled;

    [RelayCommand]
    private void FlipSectionPlane() => SectionFlip = !SectionFlip;

    [ObservableProperty]
    private bool _showDimensions;

    partial void OnShowDimensionsChanged(bool value)
    {
        _sceneService.ShowSelectionDimensions = value;
        if (value)
            InspectorTab = 2;
    }

    [RelayCommand]
    private void ToggleDimensions() => ShowDimensions = !ShowDimensions;

    public ObservableCollection<InterferenceEntry> InterferenceResults { get; } = new();
    public bool HasInterferenceResults => InterferenceResults.Count > 0;

    [ObservableProperty]
    private string _interferenceSummary = "";

    public bool HasInterferenceSummary => !string.IsNullOrEmpty(InterferenceSummary);

    partial void OnInterferenceSummaryChanged(string value) => OnPropertyChanged(nameof(HasInterferenceSummary));

    [ObservableProperty]
    private float _interferenceClearanceDisplay;

    partial void OnInterferenceClearanceDisplayChanged(float value)
    {
        if (HasInterferenceResults || HasInterferenceSummary)
            RunInterferenceCheckCore(switchTab: false);
    }

    [RelayCommand]
    private void RunInterferenceCheck() => RunInterferenceCheckCore(switchTab: true);

    private void RunInterferenceCheckCore(bool switchTab)
    {
        float clearance = UnitService.FromDisplay(MathF.Max(0f, InterferenceClearanceDisplay));
        var report = InterferenceChecker.Check(_sceneService.SceneObjects, clearance);
        InterferenceResults.Clear();
        foreach (var pair in report.Pairs)
            InterferenceResults.Add(new InterferenceEntry(pair));
        InterferenceSummary = report.Pairs.Count == 0
            ? L["InterferenceNone"]
            : string.Format(L["InterferenceSummary"], report.IntersectingCount, report.NearCount);
        OnPropertyChanged(nameof(HasInterferenceResults));
        CameraInfo = InterferenceSummary;
        if (switchTab)
            InspectorTab = 2;
    }

    /// <summary>Re-run the last interference check after language or unit changes (without switching tabs).</summary>
    private void RefreshInterferenceResults()
    {
        if (HasInterferenceResults || HasInterferenceSummary)
            RunInterferenceCheckCore(switchTab: false);
    }

    private void ClearInterferenceResults()
    {
        if (InterferenceResults.Count > 0)
            InterferenceResults.Clear();
        if (!string.IsNullOrEmpty(InterferenceSummary))
            InterferenceSummary = "";
        OnPropertyChanged(nameof(HasInterferenceResults));
    }

    [RelayCommand]
    private void AddPart(string? id)
    {
        var definition = PartsLibrary.Find(id);
        if (definition == null)
            return;
        var part = definition.Build();
        var usedNames = new HashSet<string>(_sceneService.SceneObjects.Select(o => o.Name), StringComparer.OrdinalIgnoreCase);
        part.Name = MakeUniqueName(part.Name, usedNames);
        AddWithUndo(part);
        CameraInfo = string.Format(L["VmPartAdded"], L[definition.TitleKey]);
    }

    [RelayCommand]
    private async Task ExportBom()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportBom"],
            SuggestedFileName = "bom.csv",
            DefaultExtension = "csv",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtCsv"]) { Patterns = new[] { "*.csv" } } }
        });
        if (file == null) return;

        try
        {
            BomExporter.ExportCsv(file.Path.LocalPath, _sceneService.SceneObjects.ToList());
            CameraInfo = string.Format(L["VmExported"], Path.GetFileName(file.Path.LocalPath));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportFailed"], ex.Message);
        }
    }

    // ======================= Node graphs (scene building + visual scripting) =======================

    /// <summary>Procedural scene-building graph (persisted in the project file).</summary>
    public GraphDocument SceneGraph { get; private set; } = NodeRegistry.CreateDefaultSceneGraph();

    /// <summary>Event/flow logic graph driving objects while playing (persisted in the project file).</summary>
    public GraphDocument LogicGraph { get; private set; } = NodeRegistry.CreateDefaultLogicGraph();

    /// <summary>Raised when either graph document is replaced (edit, undo, redo, load, new project).</summary>
    public event Action? GraphChanged;

    /// <summary>When enabled, scene-graph edits immediately re-bake the scene (same undo step as the edit).</summary>
    [ObservableProperty]
    private bool _autoBakeGraph = true;

    public GraphDocument GetGraph(NodeGraphKind kind) => kind == NodeGraphKind.Scene ? SceneGraph : LogicGraph;

    public bool IsScriptActive => _scriptRuntime != null;
    public double ScriptTime => _scriptRuntime?.Time ?? 0;
    public int ScriptTicks => _scriptRuntime?.TickCount ?? 0;

    /// <summary>Called by <see cref="ReplaceGraphCommand"/> on execute/undo/redo.</summary>
    public void ApplyGraphDocument(NodeGraphKind kind, GraphDocument document, bool fromUndo)
    {
        if (kind == NodeGraphKind.Scene)
            SceneGraph = document.Clone();
        else
        {
            LogicGraph = document.Clone();
            if (_scriptRuntime != null || IsAnimating)
            {
                StopScriptPlayback();
                SelectedObject?.Refresh();
                IsAnimating = false;
                _sceneService.Animation?.Stop();
            }
        }
        GraphChanged?.Invoke();
        IsModified = true;
        if (kind == NodeGraphKind.Scene && AutoBakeGraph)
            ApplySceneGraphBake(recordUndo: false);
        _sceneService.Invalidate();
    }

    /// <summary>
    /// Apply a graph edit: installs <paramref name="after"/> and records an undo step
    /// (consecutive edits sharing <paramref name="mergeKey"/> merge into one step).
    /// </summary>
    public void CommitGraphEdit(NodeGraphKind kind, GraphDocument before, GraphDocument after, string description, string? mergeKey = null)
    {
        ApplyGraphDocument(kind, after, fromUndo: false);
        if (UndoRedoManager.Instance.RecordingEnabled)
            UndoRedoManager.Instance.Record(new ReplaceGraphCommand(this, kind, before, after, description, mergeKey));
    }

    [RelayCommand]
    private void BakeSceneGraph() => ApplySceneGraphBake(recordUndo: true);

    private void ApplySceneGraphBake(bool recordUndo)
    {
        var result = SceneGraphEvaluator.Evaluate(SceneGraph);
        var roots = BuildSceneObjectsFromGraph(result);
        var before = _sceneService.SceneObjects.ToList();
        ReplaceSceneCommand? command = null;
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        var keepLighting = ReplaceSceneCommand.CloneLighting(_sceneService.Scene.Lighting);
        if (recordUndo && wasRecording)
            command = new ReplaceSceneCommand(_sceneService, "Bake scene graph", before, roots, OnSceneReplaced, keepLighting, keepLighting);

        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            StopScriptPlayback();
            _sceneService.Clear();
            ClearMeasurementState();
            ClearInterferenceResults();
            SetSelection(Array.Empty<SceneObjectViewModel>());
            foreach (var root in roots)
                _sceneService.AddExisting(root);
            RefreshKeyframes();
            if (!string.IsNullOrWhiteSpace(SearchFilter))
                ApplySearchFilter();
            _sceneService.Invalidate();
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
        }

        if (command != null)
            UndoRedoManager.Instance.Record(command);

        IsModified = true;
        CameraInfo = result.Errors.Count > 0
            ? string.Format(L["NgBakeWithErrors"], roots.Count, result.Errors.Count)
            : string.Format(L["NgBaked"], roots.Count);
    }

    private static List<SceneObjectViewModel> BuildSceneObjectsFromGraph(GraphEvaluationResult result)
    {
        var list = new List<SceneObjectViewModel>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in result.Items)
        {
            string name = MakeUniqueName(item.Name, usedNames);
            var obj = new SceneObject
            {
                Name = name,
                MeshBlueprint = item.Mesh,
                Material = item.Material
            };
            obj.Transform.Position = item.Position;
            obj.Transform.Rotation = item.Rotation;
            obj.Transform.Scale = item.Scale;
            if (item.Parametric != null)
                obj.SetCustomProperty("Parametric", item.Parametric.Clone());
            list.Add(new SceneObjectViewModel(obj));
        }
        return list;
    }

    private static string MakeUniqueName(string baseName, HashSet<string> used)
    {
        string name = string.IsNullOrWhiteSpace(baseName) ? "Object" : baseName;
        if (used.Add(name))
            return name;
        for (int i = 2; i < 100000; i++)
        {
            string candidate = $"{name} {i}";
            if (used.Add(candidate))
                return candidate;
        }
        return name;
    }

    private void StartScriptRuntimeIfNeeded()
    {
        if (LogicGraph.Nodes.Count == 0)
            return;
        if (_scriptRuntime == null || !_scriptRuntime.IsActive)
        {
            _scriptRuntime = new VisualScriptRuntime(_sceneService);
            _scriptRuntime.Configure(LogicGraph);
            _sceneService.ScriptRuntime = _scriptRuntime;
            _scriptRuntime.Play();
        }
        else
        {
            _scriptRuntime.Play();
        }
    }

    private void StopScriptPlayback()
    {
        if (_scriptRuntime != null)
        {
            _scriptRuntime.Stop();
            _scriptRuntime = null;
        }
        if (_sceneService.ScriptRuntime != null)
            _sceneService.ScriptRuntime = null;
    }

    partial void OnGizmoModeChanged(GizmoMode value)
    {
        _sceneService.GizmoMode = value;
        OnPropertyChanged(nameof(IsMoveMode));
        OnPropertyChanged(nameof(IsRotateMode));
        OnPropertyChanged(nameof(IsScaleMode));
        _sceneService.Invalidate();
    }

    partial void OnGizmoSpaceChanged(GizmoSpace value)
    {
        _sceneService.GizmoSpace = value;
        OnPropertyChanged(nameof(GizmoSpaceLabel));
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void ToggleGizmoSpace()
    {
        GizmoSpace = GizmoSpace == GizmoSpace.World ? GizmoSpace.Local : GizmoSpace.World;
    }

    partial void OnAnimationTimeChanged(double value)
    {
        if (_syncingAnimationTime) return;
        if (_sceneService.Animation != null)
        {
            _sceneService.Animation.Seek(value);
            _sceneService.Invalidate();
        }
    }

    private void NotifyGizmoModes()
    {
        OnPropertyChanged(nameof(IsMoveMode));
        OnPropertyChanged(nameof(IsRotateMode));
        OnPropertyChanged(nameof(IsScaleMode));
    }

    [RelayCommand]
    private void SetGizmoTranslate()
    {
        GizmoMode = GizmoMode.Translate;
        NotifyGizmoModes();
    }

    [RelayCommand]
    private void SetGizmoRotate()
    {
        GizmoMode = GizmoMode.Rotate;
        NotifyGizmoModes();
    }

    [RelayCommand]
    private void SetGizmoScale()
    {
        GizmoMode = GizmoMode.Scale;
        NotifyGizmoModes();
    }

    [RelayCommand]
    private void Undo()
    {
        if (IsPlaybackMode) return;
        var selected = SelectedObject;
        UndoRedoManager.Instance.Undo();
        RestoreSelection(selected);
        _sceneService.InvalidateRenderCache();
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void Redo()
    {
        if (IsPlaybackMode) return;
        var selected = SelectedObject;
        UndoRedoManager.Instance.Redo();
        RestoreSelection(selected);
        _sceneService.InvalidateRenderCache();
        _sceneService.Invalidate();
    }

    private void RestoreSelection(SceneObjectViewModel? selected)
    {
        if (selected == null || !IsInScene(selected))
        {
            SetSelectedObject(null);
            return;
        }

        selected.Refresh();
        SetSelectedObject(selected);
        UpdateLightProperties();
    }

    private bool IsInScene(SceneObjectViewModel vm)
    {
        var root = vm;
        while (root.Parent != null)
            root = root.Parent;
        return _sceneService.SceneObjects.Contains(root);
    }

    [RelayCommand]
    private async Task ImportModel()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgImportModel"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtModels"]) { Patterns = new[] { "*.glb", "*.gltf", "*.stl", "*.obj" } } }
        });

        if (files.Count == 0)
            return;

        await ImportModelPathAsync(files[0].Path.LocalPath);
    }

    public async Task ImportModelPathAsync(string path)
    {
        if (IsPlaybackMode) return;
        try
        {
            var importer = new ModelImporterService();
            var objects = importer.ImportModel(path, _sceneService);
            if (objects.Count == 0)
                throw new InvalidDataException(L["ErrNoMeshes"]);

            foreach (var vm in objects)
                AddWithUndo(vm);

            SetSelectedObject(objects[0]);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmImportFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportDepthMap()
    {
        var capture = CaptureFrameProvider == null ? null : await CaptureFrameProvider();
        if (capture == null)
        {
            await ShowErrorAsync(L["DlgExportDepth"], L["VmNoFrame"]);
            return;
        }
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportDepth"],
            SuggestedFileName = "depth.png",
            DefaultExtension = "png",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtDepthPng"]) { Patterns = new[] { "*.png" } } }
        });
        if (file == null) return;

        try
        {
            var mm = DepthSnapshot.ToMillimetres(capture.NormalizedDepth, capture.Width, capture.Height, capture.Near, capture.Far);
            var png = Png16Writer.EncodeGray16(mm, capture.Width, capture.Height);
            await File.WriteAllBytesAsync(file.Path.LocalPath, png);
            CameraInfo = string.Format(L["VmDepthExported"], Path.GetFileName(file.Path.LocalPath), capture.Width, capture.Height);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportDepthFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportCameraIntrinsics()
    {
        var capture = CaptureFrameProvider == null ? null : await CaptureFrameProvider();
        if (capture == null)
        {
            await ShowErrorAsync(L["DlgExportIntrinsics"], L["VmNoFrame"]);
            return;
        }
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportIntrinsics"],
            SuggestedFileName = "camera_intrinsics.json",
            DefaultExtension = "json",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtIntrinsicsJson"]) { Patterns = new[] { "*.json" } } }
        });
        if (file == null) return;

        try
        {
            await File.WriteAllTextAsync(file.Path.LocalPath, capture.IntrinsicsJson);
            CameraInfo = string.Format(L["VmIntrinsicsExported"], Path.GetFileName(file.Path.LocalPath));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportIntrinsicsFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportVisionPackage()
    {
        var capture = CaptureFrameProvider == null ? null : await CaptureFrameProvider();
        if (capture == null)
        {
            await ShowErrorAsync(L["DlgExportVision"], L["VmNoFrame"]);
            return;
        }
        var topLevel = GetTopLevel();
        if (topLevel == null) return;
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = L["DlgExportVisionFolder"],
            AllowMultiple = false
        });
        if (folders.Count == 0) return;
        try
        {
            var directory = folders[0].Path.LocalPath;
            var snapshots = _sceneService.SceneObjects.Select(VisionDatasetExporter.Snapshot).ToList();
            var files = VisionDatasetExporter.ExportPackage(directory, capture, snapshots,
                _currentSceneType.ToString(), _currentSceneSeed, _currentWorkpieceCount, _currentIncludeDefects);
            CameraInfo = string.Format(L["VmVisionExported"], files.Count, Path.GetFileName(directory));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportVisionFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportModel()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportModel"],
            DefaultExtension = "gltf",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtGlTF"]) { Patterns = new[] { "*.gltf" } } }
        });

        if (file == null)
            return;

        try
        {
            var exporter = new ModelExporterService();
            exporter.ExportScene(file.Path.LocalPath, _sceneService.SceneObjects.ToList());
            CameraInfo = string.Format(L["VmExported"], Path.GetFileName(file.Path.LocalPath));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportStl()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportStl"],
            SuggestedFileName = "scene.stl",
            DefaultExtension = "stl",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtStl"]) { Patterns = new[] { "*.stl" } } }
        });
        if (file == null) return;

        try
        {
            new ModelExporterService().ExportStl(file.Path.LocalPath, _sceneService.SceneObjects.ToList());
            CameraInfo = string.Format(L["VmExported"], Path.GetFileName(file.Path.LocalPath));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private async Task ExportObj()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgExportObj"],
            SuggestedFileName = "scene.obj",
            DefaultExtension = "obj",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtObj"]) { Patterns = new[] { "*.obj" } } }
        });
        if (file == null) return;

        try
        {
            new ModelExporterService().ExportObj(file.Path.LocalPath, _sceneService.SceneObjects.ToList());
            CameraInfo = string.Format(L["VmExported"], Path.GetFileName(file.Path.LocalPath));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["VmExportFailed"], ex.Message);
        }
    }

    [RelayCommand]
    private void ExpandAll()
    {
        foreach (var vm in _sceneService.SceneObjects)
            SetExpanded(vm, true);
    }

    [RelayCommand]
    private void CollapseAll()
    {
        foreach (var vm in _sceneService.SceneObjects)
            SetExpanded(vm, false);
    }

    private void SetExpanded(SceneObjectViewModel vm, bool expanded)
    {
        vm.IsExpanded = expanded;
        foreach (var child in vm.Children)
            SetExpanded(child, expanded);
    }

    [RelayCommand]
    private async Task NewProject()
    {
        if (!await ConfirmDiscardChangesAsync())
            return;

        _suppressDirty = true;
        if (IsPlaybackMode) IsPlaybackMode = false;
        Playback.Reset();
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            _sceneService.Clear();
            ClearMeasurementState();
            ClearInterferenceResults();
            StopScriptPlayback();
            SceneGraph = NodeRegistry.CreateDefaultSceneGraph();
            LogicGraph = NodeRegistry.CreateDefaultLogicGraph();
            GraphChanged?.Invoke();
            Plant.LoadPlant(null);
            UndoRedoManager.Instance.Clear();
            SetSelectedObject(null);
            RefreshKeyframes();
            _projectFilePath = "";
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
            _suppressDirty = false;
        }

        IsModified = false;
        OnPropertyChanged(nameof(Title));
    }

    [RelayCommand]
    private async Task OpenProject()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgOpenProject"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtProject"]) { Patterns = new[] { "*.vpproj" } } }
        });

        if (files.Count == 0)
            return;

        if (!await ConfirmDiscardChangesAsync())
            return;

        await LoadProjectAsync(files[0].Path.LocalPath);
    }

    [RelayCommand]
    private async Task SaveProject()
    {
        if (string.IsNullOrEmpty(_projectFilePath))
        {
            await SaveProjectAs();
            return;
        }

        await SaveProjectToAsync(_projectFilePath);
    }

    [RelayCommand]
    private async Task SaveProjectAs()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = L["DlgSaveProjectAs"],
            DefaultExtension = "vpproj",
            FileTypeChoices = new[] { new FilePickerFileType(L["FtProject"]) { Patterns = new[] { "*.vpproj" } } }
        });

        if (file != null)
            await SaveProjectToAsync(file.Path.LocalPath);
    }

    [RelayCommand]
    private async Task ClearScene()
    {
        if (IsPlaybackMode) return;
        if (!await ConfirmDiscardChangesAsync())
            return;

        var before = _sceneService.SceneObjects.ToList();
        var beforeLighting = ReplaceSceneCommand.CloneLighting(_sceneService.Scene.Lighting);
        UndoRedoManager.Instance.Execute(new ReplaceSceneCommand(_sceneService, "Clear scene", before, Array.Empty<SceneObjectViewModel>(), () =>
        {
            SetSelection(Array.Empty<SceneObjectViewModel>());
            ClearInterferenceResults();
            RefreshKeyframes();
            RefreshPlantVisualization();
            _sceneService.Invalidate();
        }, beforeLighting, null));
        IsModified = true;
    }

    [RelayCommand]
    private async Task Exit()
    {
        if (!await ConfirmDiscardChangesAsync())
            return;

        IsCloseConfirmed = true;
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>True once the user confirmed closing the app (Exit command), so the window does not prompt twice.</summary>
    public bool IsCloseConfirmed { get; private set; }

    /// <summary>Ask how to handle unsaved changes before the main window closes. Returns true when closing may proceed.</summary>
    public Task<bool> ConfirmCloseAsync() => ConfirmDiscardChangesAsync();

    private async Task<bool> ConfirmDiscardChangesAsync()
    {
        if (!IsModified)
            return true;

        var result = await DialogService.Instance.ShowUnsavedChangesAsync(L["VmDiscardTitle"], L["VmDiscardMessage"], GetOwnerWindow());
        if (result == AppDialogResult.Primary)
        {
            await SaveProject();
            return !IsModified;
        }

        return result == AppDialogResult.Secondary;
    }

    private static Window? GetOwnerWindow()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.Windows.LastOrDefault(w => w.IsActive && w.IsVisible) ?? desktop.MainWindow;
        return null;
    }

    private async Task LoadProjectAsync(string path)
    {
        try
        {
            // Parse into a temporary scene first; a bad file must not destroy
            // the user's current scene.
            var loaded = ProjectService.LoadWithMeasurements(path);
            var roots = loaded.Roots;
            var savedLighting = ProjectService.LoadSceneLighting(path);
            var savedPlant = ProjectService.LoadPlantLayout(path);

            _suppressDirty = true;
            if (IsPlaybackMode) IsPlaybackMode = false;
            Playback.Reset();
            bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
            UndoRedoManager.Instance.RecordingEnabled = false;
            try
            {
                _sceneService.Clear();
                foreach (var root in roots)
                    _sceneService.AddExisting(root);
                if (savedLighting != null)
                    ApplySceneLighting(savedLighting);

                RestoreAnimation(loaded.Keyframes, roots);
                RestoreMeasurements(loaded.Measurements);
                ClearInterferenceResults();
                StopScriptPlayback();
                SceneGraph = loaded.SceneGraph?.Clone() ?? NodeRegistry.CreateEmptySceneGraph();
                LogicGraph = loaded.LogicGraph?.Clone() ?? NodeRegistry.CreateDefaultLogicGraph();
                GraphChanged?.Invoke();
                Plant.LoadPlant(savedPlant);

                if (!string.IsNullOrWhiteSpace(SearchFilter))
                    ApplySearchFilter();

                UndoRedoManager.Instance.Clear();
                SetSelectedObject(null);
                _projectFilePath = path;
                IsModified = false;
                App.SettingsService.AddRecentProject(path);
                RefreshRecentProjects();
                _syncingAnimationTime = true;
                AnimationTime = 0;
                _syncingAnimationTime = false;
                RefreshKeyframes();
                OnPropertyChanged(nameof(Title));
            }
            finally
            {
                UndoRedoManager.Instance.RecordingEnabled = wasRecording;
                _suppressDirty = false;
            }
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["ErrOpenProjectFailed"], ex.Message);
        }
    }

    private void ApplySceneLighting(LightingData lighting)
    {
        var target = _sceneService.Scene.Lighting;
        target.Ambient.Intensity = lighting.Ambient.Intensity;
        target.Ambient.Color = lighting.Ambient.Color;
        target.DirectionalLight = lighting.DirectionalLight;
        target.PointLights.Clear();
        target.PointLights.AddRange(lighting.PointLights);
        target.SpotLights.Clear();
        target.SpotLights.AddRange(lighting.SpotLights);
    }

    private async Task SaveProjectToAsync(string path)
    {
        try
        {
            ProjectService.Save(path, SceneRootsForSave(), _sceneService.Animation, null, MeasurementDataSnapshot(), SceneGraph, LogicGraph, _sceneService.Scene.Lighting, Plant.Plant);
            _projectFilePath = path;
            IsModified = false;
            App.SettingsService.AddRecentProject(path);
            RefreshRecentProjects();
            OnPropertyChanged(nameof(Title));
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["ErrSaveProjectFailed"], ex.Message);
        }
    }

    private List<ProjectMeasurementData> MeasurementDataSnapshot()
        => Measurements.Select(m => m.ToData()).ToList();

    private void RestoreAnimation(IReadOnlyList<ProjectKeyframeData> keyframes, IReadOnlyList<SceneObjectViewModel> roots)
    {
        if (keyframes.Count == 0)
        {
            _sceneService.Animation = null;
            return;
        }

        var objects = new Dictionary<string, SceneObject>();
        void Walk(SceneObjectViewModel vm, string path)
        {
            objects[path] = vm.SceneObject;
            for (int i = 0; i < vm.Children.Count; i++)
                Walk(vm.Children[i], $"{path}/{i}");
        }

        for (int i = 0; i < roots.Count; i++)
            Walk(roots[i], i.ToString());

        var animation = new AnimationService();
        foreach (var frame in keyframes)
        {
            if (!objects.TryGetValue(frame.ObjectPath, out var obj))
                continue;

            bool legacyAllChannels = frame.Channels == null || frame.Channels.Length == 0;
            bool hasPosition = legacyAllChannels || frame.Channels!.Contains(nameof(AnimationChannel.Position));
            bool hasRotation = legacyAllChannels || frame.Channels!.Contains(nameof(AnimationChannel.Rotation));
            bool hasScale = legacyAllChannels || frame.Channels!.Contains(nameof(AnimationChannel.Scale));
            var easing = Enum.TryParse<EasingMode>(frame.Easing, ignoreCase: true, out var parsed) ? parsed : EasingMode.Linear;

            animation.RestoreKeyframe(
                obj,
                frame.Time,
                ToVector3(frame.Position, Vector3D<float>.Zero),
                ToQuaternion(frame.Rotation),
                ToVector3(frame.Scale, Vector3D<float>.One),
                easing,
                hasPosition,
                hasRotation,
                hasScale);
        }

        _sceneService.Animation = animation;
    }

    private static Vector3D<float> ToVector3(float[]? values, Vector3D<float> fallback)
        => values != null && values.Length >= 3
            ? new Vector3D<float>(values[0], values[1], values[2])
            : fallback;

    private static Quaternion<float> ToQuaternion(float[]? values)
        => values != null && values.Length >= 4
            ? new Quaternion<float>(values[0], values[1], values[2], values[3])
            : Quaternion<float>.Identity;

    /// <summary>Surface an unexpected error from async UI work (drop handling, close confirmation) without crashing.</summary>
    public Task ShowUnexpectedErrorAsync(string message) => ShowErrorAsync(L["ErrUnexpected"], message);

    private async Task ShowErrorAsync(string title, string message)
    {
        System.Diagnostics.Debug.WriteLine($"[MainViewModel] {title}: {message}");
        try
        {
            await DialogService.Instance.ShowMessageAsync(title, message, AppDialogKind.Error, GetOwnerWindow());
        }
        catch
        {
            // Headless/design-time contexts may not have a window manager.
        }
    }

    private static Window? GetTopLevel()
    {
        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.MainWindow;
        return null;
    }
}

public sealed class KeyframeEntry
{
    public KeyframeEntry(double time, EasingMode easing, IReadOnlyList<EasingOption> options)
    {
        Time = time;
        Easing = easing;
        EasingOptions = options;
        SelectedEasing = options.FirstOrDefault(o => o.Mode == easing);
    }

    public double Time { get; }
    public EasingMode Easing { get; set; }
    public IReadOnlyList<EasingOption> EasingOptions { get; }
    public EasingOption? SelectedEasing { get; set; }
    public string Label => $"{Time:0.00}s";
}

/// <summary>Localized easing choice shown in the timeline keyframe list.</summary>
public sealed class EasingOption
{
    public EasingOption(EasingMode mode, string resourceKey)
    {
        Mode = mode;
        ResourceKey = resourceKey;
    }

    public EasingMode Mode { get; }
    public string ResourceKey { get; }
    public string Label => LocalizationService.Instance[ResourceKey];
    public override string ToString() => Label;
}

/// <summary>UI entry for one measurement: world endpoints, formatted read-outs and label position.</summary>
public sealed partial class MeasurementEntry : ObservableObject
{
    public Vector3D<float> A { get; }
    public Vector3D<float> B { get; }

    [ObservableProperty]
    private string _label = "";

    [ObservableProperty]
    private string _deltaText = "";

    [ObservableProperty]
    private double _screenX;

    [ObservableProperty]
    private double _screenY;

    [ObservableProperty]
    private bool _isLabelVisible;

    public MeasurementEntry(Vector3D<float> a, Vector3D<float> b)
    {
        A = a;
        B = b;
        RefreshLabel();
    }

    public Vector3D<float> Midpoint => (A + B) * 0.5f;

    public void RefreshLabel()
    {
        var d = B - A;
        Label = UnitService.Format(d.Length);
        DeltaText = $"ΔX {UnitService.Format(d.X)}  ΔY {UnitService.Format(d.Y)}  ΔZ {UnitService.Format(d.Z)}";
    }

    public ProjectMeasurementData ToData() => new()
    {
        A = new[] { A.X, A.Y, A.Z },
        B = new[] { B.X, B.Y, B.Z }
    };

    /// <summary>Place the label near the projected midpoint. Pass null to hide it.</summary>
    public void UpdateScreen(Vector2D<float>? projectedMidpoint)
    {
        if (projectedMidpoint.HasValue)
        {
            ScreenX = projectedMidpoint.Value.X + 12;
            ScreenY = projectedMidpoint.Value.Y - 30;
            IsLabelVisible = true;
        }
        else
        {
            IsLabelVisible = false;
        }
    }
}

public sealed class InterferenceEntry
{
    public bool IsIntersecting { get; }
    public bool IsNear => !IsIntersecting;
    public string Title { get; }
    public string Detail { get; }

    public InterferenceEntry(InterferencePair pair)
    {
        IsIntersecting = pair.Intersects;
        Title = $"{pair.NameA}  ×  {pair.NameB}";
        var L = LocalizationService.Instance;
        Detail = pair.Intersects
            ? string.Format(L["InterferenceOverlap"], UnitService.Format(pair.Depth),
                UnitService.Format(pair.Overlap.X), UnitService.Format(pair.Overlap.Y), UnitService.Format(pair.Overlap.Z))
            : string.Format(L["InterferenceGap"], UnitService.Format(pair.Gap));
    }
}

public sealed class RecentProjectEntry
{
    public RecentProjectEntry(string fullPath)
    {
        FullPath = fullPath;
        FileName = Path.GetFileName(fullPath);
        Folder = Path.GetDirectoryName(fullPath) ?? "";
    }

    public string FullPath { get; }
    public string FileName { get; }
    public string Folder { get; }
}

public enum GizmoMode
{
    Translate,
    Rotate,
    Scale
}

public enum GizmoSpace
{
    World,
    Local
}
