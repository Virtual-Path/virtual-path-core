using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using VirtualPathCore.Contracts.Services;
using VirtualPathCore.Graphics.OpenGL;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class MainView : UserControl
{
    private readonly IDrawingService _drawingService1;
    private SceneService? _sceneService;
    private MainViewModel? _viewModel;
    private bool _rendererReady;
    private bool _drawingServiceLoaded;

    public bool IsRendererReady { get; private set; }
    public Action? RendererReady;
    public SimpleDrawingService? DrawingService => _drawingService1 as SimpleDrawingService;

    public MainView()
    {
        InitializeComponent();

        _drawingService1 = new SimpleDrawingService();

        glRenderer1.OnLoad += OnRendererLoaded;
        glRenderer1.OnUnload += () => (_drawingService1 as SimpleDrawingService)?.Unload();
        glRenderer1.OnUpdate += d => _drawingService1.Update(d);
        glRenderer1.OnRender += d => _drawingService1.Render(d);

        glRenderer1.OnMouseDown += (x, y) => { if (_drawingService1 is SimpleDrawingService s) s.OnMouseDown(x, y); };
        glRenderer1.OnMouseUp += () => { if (_drawingService1 is SimpleDrawingService s) s.OnMouseUp(); };
        glRenderer1.OnMouseMove += (x, y) => { if (_drawingService1 is SimpleDrawingService s) s.OnMouseMove(x, y); };
        glRenderer1.OnScroll += d => { if (_drawingService1 is SimpleDrawingService s) s.OnScroll(d); };
        glRenderer1.OnRightMouseDown += (x, y) => { if (_drawingService1 is SimpleDrawingService s) s.OnRightMouseDown(x, y); };
        glRenderer1.OnRightMouseUp += () => { if (_drawingService1 is SimpleDrawingService s) s.OnRightMouseUp(); };

        UpdateViewportLabels();
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);

        if (_viewModel != null)
        {
            _viewModel.FrameRequested -= OnFrameRequested;
            _viewModel.ResetCameraRequested -= OnResetCameraRequested;
            _viewModel.IndustrialSceneGenerated -= OnIndustrialSceneGenerated;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.CaptureFrameProvider = null;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel == null)
            return;

        _viewModel.FrameRequested += OnFrameRequested;
        _viewModel.ResetCameraRequested += OnResetCameraRequested;
        _viewModel.IndustrialSceneGenerated += OnIndustrialSceneGenerated;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.CaptureFrameProvider = CaptureFrame;

        _sceneService = _viewModel.SceneService;
        glRenderer1.MsaaSamples = _viewModel.MsaaSamples;
        UpdateViewportLabels();

        if (_rendererReady)
            InitializeDrawingService();
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.MsaaSamples) && _viewModel != null)
            glRenderer1.MsaaSamples = _viewModel.MsaaSamples;

        if (e.PropertyName is nameof(MainViewModel.ShowTopView)
            or nameof(MainViewModel.ShowFrontView)
            or nameof(MainViewModel.ShowRightView))
        {
            UpdateViewportLabels();
        }
    }

    private void UpdateViewportLabels()
    {
        if (_viewModel == null)
            return;

        var scene = _viewModel.SceneService.Scene;
        TopViewLabel.IsVisible = false;
        FrontViewLabel.IsVisible = false;
        RightViewLabel.IsVisible = false;

        var extras = new List<Border>();
        if (scene.ShowTopView)
            extras.Add(TopViewLabel);
        if (scene.ShowFrontView)
            extras.Add(FrontViewLabel);
        if (scene.ShowRightView)
            extras.Add(RightViewLabel);

        int total = 1 + extras.Count;
        if (total == 2 && extras.Count == 1)
        {
            PlaceLabel(extras[0], 0, 1, VerticalAlignment.Top, HorizontalAlignment.Right);
        }
        else if (total == 3 && extras.Count == 2)
        {
            PlaceLabel(extras[0], 0, 1, VerticalAlignment.Top, HorizontalAlignment.Right);
            PlaceLabel(extras[1], 1, 1, VerticalAlignment.Bottom, HorizontalAlignment.Right);
        }
        else if (total == 4)
        {
            PlaceLabel(TopViewLabel, 0, 1, VerticalAlignment.Top, HorizontalAlignment.Right);
            PlaceLabel(FrontViewLabel, 1, 0, VerticalAlignment.Bottom, HorizontalAlignment.Left);
            PlaceLabel(RightViewLabel, 1, 1, VerticalAlignment.Bottom, HorizontalAlignment.Right);
        }
    }

    private static void PlaceLabel(Border label, int row, int column,
        VerticalAlignment vertical, HorizontalAlignment horizontal)
    {
        label.IsVisible = true;
        Grid.SetRow(label, row);
        Grid.SetColumn(label, column);
        label.VerticalAlignment = vertical;
        label.HorizontalAlignment = horizontal;
    }

    private void OnFrameRequested(Silk.NET.Maths.Vector3D<float> target)
        => DrawingService?.FrameOn(target);

    private void OnResetCameraRequested()
        => DrawingService?.ResetView();

    private void OnIndustrialSceneGenerated(SceneCameraPreset preset)
    {
        var service = DrawingService;
        if (service == null) return;
        service.SetCameraPose(preset.Target, preset.Distance, preset.PitchDegrees, preset.YawDegrees);
        service.SetCameraFov(preset.FovDegrees);
        glRenderer1.RequestRender();
    }

    /// <summary>Capture the current viewport depth buffer and camera intrinsics for export/inspection.</summary>
    public CameraCapture? CaptureFrame()
    {
        if (!IsRendererReady || DrawingService == null)
            return null;
        int width = glRenderer1.SceneWidth;
        int height = glRenderer1.SceneHeight;
        if (width <= 0 || height <= 0)
            return null;
        var depth = glRenderer1.ReadDepthNormalized();
        if (depth == null)
            return null;
        var rgba = glRenderer1.ReadColorRgba();
        var service = DrawingService;
        string json = DepthSnapshot.BuildIntrinsicsJson(width, height, service.CameraFovDegrees,
            service.CameraPosition, service.CameraFront, service.CameraRight, service.CameraUp,
            service.CameraNear, service.CameraFar);
        return new CameraCapture(width, height, depth, service.CameraNear, service.CameraFar, json, rgba);
    }

    private void OnRendererLoaded()
    {
        _rendererReady = true;
        if (_sceneService != null)
            InitializeDrawingService();
    }

    private void InitializeDrawingService()
    {
        if (_drawingServiceLoaded || _sceneService == null)
            return;

        _drawingService1.Load(new object[] { glRenderer1, _sceneService });
        _drawingServiceLoaded = true;
        IsRendererReady = true;
        RendererReady?.Invoke();
    }
}
