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
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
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
        IndustrialSceneGenerator.Build(_sceneService, options);
        _currentSceneType = options.SceneType;
        _currentSceneSeed = options.Seed;
        _currentWorkpieceCount = options.WorkpieceCount;
        _currentIncludeDefects = options.IncludeDefects;
        SelectedObject = null;
        IndustrialSceneGenerated?.Invoke(IndustrialSceneGenerator.GetCameraPreset(options.SceneType));
        IsModified = true;
        CameraInfo = string.Format(L["VmGeneratedScene"], options.SceneType, _sceneService.SceneObjects.Count, options.Seed);
    }

    public SceneService SceneService => _sceneService;

    public ObservableCollection<SceneObjectViewModel> SceneObjects => _sceneService.SceneObjects;

    [ObservableProperty]
    private SceneObjectViewModel? _selectedObject;

    [ObservableProperty]
    private int _msaaSamples = App.SettingsService?.GetMsaaSamples() ?? 4;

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

    // Gizmo mode
    [ObservableProperty]
    private GizmoMode _gizmoMode = GizmoMode.Translate;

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
                OnPropertyChanged(nameof(Title));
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
    }

    private void OnLanguageChanged()
    {
        OnPropertyChanged(nameof(Title));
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
        ApplySearchFilter();
    }

    private void OnScenePropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Scene.ShowGrid))
            ShowGrid = _sceneService.Scene.ShowGrid;
    }

    private void ApplySearchFilter()
    {
        foreach (var vm in _sceneService.SceneObjects)
            ApplyFilterToItem(vm, ancestorMatches: false);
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
        if (SelectedObject == null)
            return;

        UndoRedoManager.Instance.Execute(new DeleteObjectCommand(_sceneService, SelectedObject));
        SetSelectedObject(null);
    }

    [RelayCommand]
    private void DuplicateSelected()
    {
        if (SelectedObject == null)
            return;

        AddWithUndo(SelectedObject.Clone());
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
    }

    [RelayCommand]
    private void PlayAnimation()
    {
        _sceneService.Animation ??= new AnimationService();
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
        AnimationTime = 0;
        _sceneService.Invalidate();
    }

    partial void OnGizmoModeChanged(GizmoMode value)
    {
        _sceneService.GizmoMode = value;
    }

    [RelayCommand]
    private void SetGizmoTranslate() => GizmoMode = GizmoMode.Translate;

    [RelayCommand]
    private void SetGizmoRotate() => GizmoMode = GizmoMode.Rotate;

    [RelayCommand]
    private void SetGizmoScale() => GizmoMode = GizmoMode.Scale;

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

        try
        {
            var importer = new ModelImporterService();
            var objects = importer.ImportModel(files[0].Path.LocalPath, _sceneService);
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

        _suppressDirty = true;
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            _sceneService.Clear();
            UndoRedoManager.Instance.Clear();
            SetSelectedObject(null);
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
            _suppressDirty = false;
        }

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

        var box = MessageBoxManager.GetMessageBoxStandard(
            L["VmDiscardTitle"],
            L["VmDiscardMessage"],
            ButtonEnum.YesNoCancel,
            Icon.Warning);

        var result = await box.ShowAsync();
        if (result == ButtonResult.Yes)
        {
            await SaveProject();
            return !IsModified;
        }

        return result == ButtonResult.No;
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

            animation.AddKeyframe(
                obj,
                frame.Time,
                ToVector3(frame.Position, Vector3D<float>.Zero),
                ToQuaternion(frame.Rotation),
                ToVector3(frame.Scale, Vector3D<float>.One));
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
            var box = MessageBoxManager.GetMessageBoxStandard(title, message, ButtonEnum.Ok, Icon.Error);
            await box.ShowAsync();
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

public enum GizmoMode
{
    Translate,
    Rotate,
    Scale
}
