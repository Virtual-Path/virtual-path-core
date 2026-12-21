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
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;

namespace VirtualPathCore.ViewModels;

public partial class MainViewModel : ViewModelBase
{
    private static LocalizationService L => LocalizationService.Instance;

    private readonly SceneService _sceneService = null!;
    private string _projectFilePath = "";
    private bool _isModified;
    private bool _suppressDirty;
    private bool _updatingLight;
    private readonly List<SceneObjectViewModel> _selectedObjects = new();
    private bool _syncingAnimationTime;
    private DispatcherTimer? _playbackTimer;
    private DispatcherTimer? _autoSaveTimer;

    private static string AutoSavePath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "VirtualPathCore", "autosave.vpproj");

    /// <summary>Raised when the camera should frame a world-space point.</summary>
    public event Action<Vector3D<float>>? FrameRequested;

    /// <summary>Raised when the camera should return to its default pose.</summary>
    public event Action? ResetCameraRequested;

    /// <summary>Set by MainView: returns the current depth buffer and camera intrinsics.</summary>
    public Func<CameraCapture?>? CaptureFrameProvider { get; set; }

    /// <summary>Raised after an industrial scene has been generated so the viewport can frame it.</summary>
    public event Action<SceneCameraPreset>? IndustrialSceneGenerated;

    private IndustrialSceneType _currentSceneType = IndustrialSceneType.InspectionLine;
    private int _currentSceneSeed = 42;
    private int _currentWorkpieceCount = 8;
    private bool _currentIncludeDefects = true;

    /// <summary>Build a procedural industrial scene into the editor and frame it with the matching camera preset.</summary>
    public void GenerateIndustrialScene(IndustrialSceneOptions options)
    {
        if (options == null) throw new ArgumentNullException(nameof(options));
        var before = _sceneService.SceneObjects.ToList();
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
        _currentSceneType = options.SceneType;
        _currentSceneSeed = options.Seed;
        _currentWorkpieceCount = options.WorkpieceCount;
        _currentIncludeDefects = options.IncludeDefects;
        SetSelection(Array.Empty<SceneObjectViewModel>());
        RefreshKeyframes();
        var after = _sceneService.SceneObjects.ToList();
        UndoRedoManager.Instance.Clear();
        if (wasRecording)
        {
            UndoRedoManager.Instance.Record(new ReplaceSceneCommand(_sceneService, "Generate industrial scene", before, after, OnSceneReplaced));
        }
        IndustrialSceneGenerated?.Invoke(IndustrialSceneGenerator.GetCameraPreset(options.SceneType));
        IsModified = true;
        CameraInfo = string.Format(L["VmGeneratedScene"], options.SceneType, _sceneService.SceneObjects.Count, options.Seed);
    }

    private void OnSceneReplaced()
    {
        SetSelection(Array.Empty<SceneObjectViewModel>());
        RefreshKeyframes();
        if (!string.IsNullOrWhiteSpace(SearchFilter))
            ApplySearchFilter();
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
        _sceneService.Scene.PropertyChanged += OnScenePropertyChanged;
        _sceneService.SceneChanged += OnSceneChanged;
        UndoRedoManager.Instance.StateChanged += OnUndoStateChanged;
        UndoRedoManager.Instance.RecordingEnabled = true;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        OnUndoStateChanged();
        RefreshRecentProjects();
        RefreshKeyframes();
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
        _playbackTimer.Start();
        RestartAutoSaveTimer();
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
        if (!IsModified || _sceneService.SceneObjects.Count == 0) return;
        try
        {
            bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
            UndoRedoManager.Instance.RecordingEnabled = false;
            try
            {
                ProjectService.Save(AutoSavePath, _sceneService.SceneObjects.ToList(), _sceneService.Animation, Path.GetFileNameWithoutExtension(AutoSavePath));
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
        RefreshKeyframes();
    }

    private void OnSceneChanged()
    {
        if (!_suppressDirty)
            IsModified = true;
    }

    private void OnUndoStateChanged()
    {
        CanUndo = UndoRedoManager.Instance.CanUndo;
        CanRedo = UndoRedoManager.Instance.CanRedo;
    }

    partial void OnSelectedObjectChanged(SceneObjectViewModel? value)
    {
        OnPropertyChanged(nameof(HasSelectedObject));
        OnPropertyChanged(nameof(HasNoSelectedObject));
        UpdateLightProperties();
        _sceneService.SelectedObject = value;
        RefreshKeyframes();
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

    public async Task HandleDroppedFileAsync(string path)
    {
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext == ".vpproj")
            await OpenProjectFromPathAsync(path);
        else if (ext is ".gltf" or ".glb")
            await ImportModelPathAsync(path);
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
        }
        OnPropertyChanged(nameof(SelectionCount));
        OnPropertyChanged(nameof(SelectedObjects));
        OnPropertyChanged(nameof(HasMultipleSelection));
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

    [RelayCommand]
    private void DeleteSelected()
    {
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
        if (SelectedObject == null) return;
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
        if (SelectedObject == null) return;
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
        _sceneService.Animation ??= new AnimationService();
        _sceneService.Animation.Seek(AnimationTime);
        _sceneService.Animation.Play();
        IsAnimating = true;
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void PauseAnimation()
    {
        _sceneService.Animation?.Pause();
        IsAnimating = false;
    }

    [RelayCommand]
    private void StopAnimation()
    {
        _sceneService.Animation?.Stop();
        IsAnimating = false;
        _syncingAnimationTime = true;
        AnimationTime = 0;
        _syncingAnimationTime = false;
        _sceneService.Animation?.Seek(0);
        _sceneService.Invalidate();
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
        var selected = SelectedObject;
        UndoRedoManager.Instance.Undo();
        RestoreSelection(selected);
        _sceneService.Invalidate();
    }

    [RelayCommand]
    private void Redo()
    {
        var selected = SelectedObject;
        UndoRedoManager.Instance.Redo();
        RestoreSelection(selected);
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
            FileTypeFilter = new[] { new FilePickerFileType(L["FtModels"]) { Patterns = new[] { "*.glb", "*.gltf" } } }
        });

        if (files.Count == 0)
            return;

        await ImportModelPathAsync(files[0].Path.LocalPath);
    }

    public async Task ImportModelPathAsync(string path)
    {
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
        var capture = CaptureFrameProvider?.Invoke();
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
        var capture = CaptureFrameProvider?.Invoke();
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
        var capture = CaptureFrameProvider?.Invoke();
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
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            _sceneService.Clear();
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
        if (!await ConfirmDiscardChangesAsync())
            return;

        var before = _sceneService.SceneObjects.ToList();
        UndoRedoManager.Instance.Execute(new ReplaceSceneCommand(_sceneService, "Clear scene", before, Array.Empty<SceneObjectViewModel>(), () =>
        {
            SetSelection(Array.Empty<SceneObjectViewModel>());
            RefreshKeyframes();
            _sceneService.Invalidate();
        }));
        IsModified = true;
    }

    [RelayCommand]
    private async Task Exit()
    {
        if (!await ConfirmDiscardChangesAsync())
            return;

        if (Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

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
            var loaded = ProjectService.LoadWithKeyframes(path);
            var roots = loaded.Roots;

            _suppressDirty = true;
            bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
            UndoRedoManager.Instance.RecordingEnabled = false;
            try
            {
                _sceneService.Clear();
                foreach (var root in roots)
                    _sceneService.AddExisting(root);

                RestoreAnimation(loaded.Keyframes, roots);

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

    private async Task SaveProjectToAsync(string path)
    {
        try
        {
            ProjectService.Save(path, _sceneService.SceneObjects.ToList(), _sceneService.Animation);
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
