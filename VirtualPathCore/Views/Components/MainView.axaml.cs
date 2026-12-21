using System;
using System.Collections.Generic;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Silk.NET.Maths;
using VirtualPathCore.Contracts.Services;
using VirtualPathCore.Helpers;
using Point = Avalonia.Point;
using VirtualPathCore.Graphics.Core;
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

    private bool _pointerPressed;
    private Point _pressPoint;
    private int _pressClickCount;
    private long _lastHoverTick;
    private GizmoDragState? _gizmoDrag;

    public bool IsRendererReady { get; private set; }
    public Action? RendererReady;
    public SimpleDrawingService? DrawingService => _drawingService1 as SimpleDrawingService;

    private sealed class GizmoDragState
    {
        public SceneObjectViewModel Object = null!;
        public int Axis;
        public GizmoMode Mode;
        public Vector3D<float> AxisUnit;
        public Vector3D<float> StartWorldPosition;
        public Vector3D<float> StartLocalPosition;
        public Quaternion<float> StartLocalRotation;
        public Vector3D<float> StartLocalScale;
        public Vector2D<float> OriginScreen;
        public float AxisPxLength;
        public float WorldPerPixel;
        public float RotationSign;
        public Quaternion<float>? ParentRotationInverse;
    }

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

        glRenderer1.PointerPressed += OnViewportPointerPressed;
        glRenderer1.PointerMoved += OnViewportPointerMoved;
        glRenderer1.PointerReleased += OnViewportPointerReleased;
        glRenderer1.PointerExited += (_, _) =>
        {
            if (_sceneService != null)
                _sceneService.HoveredObject = null;
        };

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

        if (e.PropertyName == nameof(MainViewModel.DefaultFov) && _viewModel != null)
            DrawingService?.SetCameraFov(SettingsService.ClampFov(_viewModel.DefaultFov));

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

    // ======================= Viewport picking & gizmo interaction =======================

    private float ViewWidth => (float)Math.Max(1.0, glRenderer1.Bounds.Width);
    private float ViewHeight => (float)Math.Max(1.0, glRenderer1.Bounds.Height);

    private void OnViewportPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_viewModel == null || _sceneService == null || DrawingService == null)
            return;
        var point = e.GetCurrentPoint(glRenderer1);
        if (!point.Properties.IsLeftButtonPressed)
            return;

        var pos = e.GetPosition(glRenderer1);
        _pointerPressed = true;
        _pressPoint = pos;
        _pressClickCount = e.ClickCount;

        if (TryBeginGizmoDrag(pos))
        {
            // Gizmo drag takes priority over orbiting; orbit is suspended until release.
            e.Handled = false;
        }
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_viewModel == null || _sceneService == null || DrawingService == null)
            return;
        var pos = e.GetPosition(glRenderer1);

        if (_gizmoDrag != null)
        {
            UpdateGizmoDrag(pos);
            return;
        }

        if (_pointerPressed)
            return;

        long now = Environment.TickCount64;
        if (now - _lastHoverTick < 70) return;
        _lastHoverTick = now;
        var hit = PickingService.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
        var hovered = hit?.Object;
        if (!ReferenceEquals(_sceneService.HoveredObject, hovered))
            _sceneService.HoveredObject = hovered;
    }

    private void OnViewportPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_gizmoDrag != null)
        {
            _gizmoDrag.Object.EndTransformDrag();
            _gizmoDrag = null;
            DrawingService?.SuspendOrbit(false);
            _pointerPressed = false;
            glRenderer1.RequestRender();
            return;
        }

        bool wasPressed = _pointerPressed;
        _pointerPressed = false;

        if (!wasPressed || _viewModel == null || _sceneService == null || DrawingService == null)
            return;
        if (e.InitialPressMouseButton != MouseButton.Left)
            return;

        var pos = e.GetPosition(glRenderer1);
        if (Math.Abs(pos.X - _pressPoint.X) > 4 || Math.Abs(pos.Y - _pressPoint.Y) > 4)
            return;

        var hit = PickingService.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
        if (hit != null)
        {
            _viewModel.SetSelectedObject(hit.Value.Object);
            if (_pressClickCount >= 2)
                _viewModel.FrameSelectedCommand.Execute(null);
        }
        else if (_pressClickCount < 2)
        {
            _viewModel.SetSelectedObject(null);
        }
        glRenderer1.RequestRender();
    }

    private bool TryBeginGizmoDrag(Point pos)
    {
        if (_viewModel?.SelectedObject is not { } vm || !vm.IsVisible || _sceneService == null)
            return false;
        var service = DrawingService;
        if (service == null) return false;
        var camera = service.Camera;
        var worldPos = vm.WorldPosition;
        float dist = Vector3D.Distance(camera.Position, worldPos);
        float scale = dist * 0.15f;
        if (scale < 1e-5f) return false;

        var origin2D = PickingService.Project(worldPos, camera, ViewWidth, ViewHeight);
        if (origin2D == null) return false;

        var mode = _sceneService.GizmoMode;
        int bestAxis = -1;
        float bestDistance = 11f;
        Vector2D<float> bestAxisScreen = default;
        float bestPxLength = 0f;

        for (int axis = 0; axis < 3; axis++)
        {
            var unit = AxisUnit(axis);
            if (mode == GizmoMode.Rotate)
            {
                float radius = 0.6f * scale;
                var u = AxisUnit((axis + 1) % 3);
                var v = AxisUnit((axis + 2) % 3);
                const int segments = 40;
                Vector2D<float>? prev = null;
                for (int i = 0; i <= segments; i++)
                {
                    float a = i * 2f * MathF.PI / segments;
                    var p = worldPos + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
                    var p2 = PickingService.Project(p, camera, ViewWidth, ViewHeight);
                    if (p2 != null && prev != null)
                    {
                        float d = DistanceToSegment(new Vector2D<float>((float)pos.X, (float)pos.Y), prev.Value, p2.Value);
                        if (d < bestDistance)
                        {
                            bestDistance = d;
                            bestAxis = axis;
                        }
                    }
                    prev = p2;
                }
            }
            else
            {
                var tipWorld = worldPos + unit * (0.5f * scale);
                var tip2D = PickingService.Project(tipWorld, camera, ViewWidth, ViewHeight);
                if (tip2D == null) continue;
                var p = new Vector2D<float>((float)pos.X, (float)pos.Y);
                float d = DistanceToSegment(p, origin2D.Value, tip2D.Value);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    bestAxis = axis;
                    bestAxisScreen = tip2D.Value - origin2D.Value;
                    bestPxLength = MathF.Sqrt(bestAxisScreen.X * bestAxisScreen.X + bestAxisScreen.Y * bestAxisScreen.Y);
                }
            }
        }

        if (bestAxis < 0) return false;

        var axisUnit = AxisUnit(bestAxis);
        if (mode != GizmoMode.Rotate)
        {
            bestAxisScreen = PickingService.Project(worldPos + axisUnit * (0.5f * scale), camera, ViewWidth, ViewHeight)!.Value - origin2D.Value;
            bestPxLength = MathF.Sqrt(bestAxisScreen.X * bestAxisScreen.X + bestAxisScreen.Y * bestAxisScreen.Y);
            if (bestPxLength < 0.5f) return false;
        }

        Quaternion<float>? parentInv = null;
        if (vm.Parent != null)
        {
            var pm = vm.Parent.SceneObject.Transform.WorldMatrix;
            var rotM = new Matrix4X4<float>(pm.M11, pm.M12, pm.M13, 0, pm.M21, pm.M22, pm.M23, 0, pm.M31, pm.M32, pm.M33, 0, 0, 0, 0, 1);
            parentInv = InvertQuat(Quaternion<float>.CreateFromRotationMatrix(rotM));
        }

        float rotationSign = mode == GizmoMode.Rotate ? (Vector3D.Dot(axisUnit, camera.Front) >= 0 ? 1f : -1f) : 1f;

        _gizmoDrag = new GizmoDragState
        {
            Object = vm,
            Axis = bestAxis,
            Mode = mode,
            AxisUnit = axisUnit,
            StartWorldPosition = worldPos,
            StartLocalPosition = vm.SceneObject.Transform.Position,
            StartLocalRotation = vm.SceneObject.Transform.Rotation,
            StartLocalScale = vm.SceneObject.Transform.Scale,
            OriginScreen = origin2D.Value,
            AxisPxLength = mode == GizmoMode.Rotate ? 1f : bestPxLength,
            WorldPerPixel = mode == GizmoMode.Rotate ? 1f : (0.5f * scale) / bestPxLength,
            RotationSign = rotationSign,
            ParentRotationInverse = parentInv
        };
        vm.BeginTransformDrag();
        service.SuspendOrbit(true);
        return true;
    }

    private void UpdateGizmoDrag(Point pos)
    {
        var drag = _gizmoDrag;
        if (drag == null) return;

        float dx = (float)(pos.X - _pressPoint.X);
        float dy = (float)(pos.Y - _pressPoint.Y);
        var tipAtScale = PickingService.Project(drag.StartWorldPosition + drag.AxisUnit * (drag.AxisPxLength * drag.WorldPerPixel), DrawingService!.Camera, ViewWidth, ViewHeight);

        if (drag.Mode == GizmoMode.Translate)
        {
            Vector2D<float> axisDir = tipAtScale != null ? tipAtScale.Value - drag.OriginScreen : new Vector2D<float>(1, 0);
            float len = MathF.Sqrt(axisDir.X * axisDir.X + axisDir.Y * axisDir.Y);
            if (len < 1e-4f) return;
            float along = (dx * axisDir.X + dy * axisDir.Y) / len;
            var newWorld = drag.StartWorldPosition + drag.AxisUnit * (along * drag.WorldPerPixel);
            var localPos = newWorld;
            if (drag.Object.Parent != null)
                localPos = Vector3D.Transform(newWorld, drag.Object.Parent.SceneObject.Transform.WorldMatrix.Invert());
            drag.Object.UpdateTransformDrag(localPos, drag.StartLocalRotation, drag.StartLocalScale);
        }
        else if (drag.Mode == GizmoMode.Scale)
        {
            Vector2D<float> axisDir = tipAtScale != null ? tipAtScale.Value - drag.OriginScreen : new Vector2D<float>(1, 0);
            float len = MathF.Sqrt(axisDir.X * axisDir.X + axisDir.Y * axisDir.Y);
            if (len < 1e-4f) return;
            float along = (dx * axisDir.X + dy * axisDir.Y) / len;
            float factor = Math.Clamp(1f + along / MathF.Max(1f, len), 0.05f, 100f);
            var s = drag.StartLocalScale;
            if (drag.Axis == 0) s = new Vector3D<float>(drag.StartLocalScale.X * factor, s.Y, s.Z);
            else if (drag.Axis == 1) s = new Vector3D<float>(s.X, drag.StartLocalScale.Y * factor, s.Z);
            else s = new Vector3D<float>(s.X, s.Y, drag.StartLocalScale.Z * factor);
            drag.Object.UpdateTransformDrag(drag.StartLocalPosition, drag.StartLocalRotation, s);
        }
        else
        {
            float startAngle = MathF.Atan2((float)_pressPoint.Y - drag.OriginScreen.Y, (float)_pressPoint.X - drag.OriginScreen.X);
            float currentAngle = MathF.Atan2((float)pos.Y - drag.OriginScreen.Y, (float)pos.X - drag.OriginScreen.X);
            float delta = (currentAngle - startAngle) * drag.RotationSign;
            var qDelta = Quaternion<float>.CreateFromAxisAngle(drag.AxisUnit, delta);
            var localRot = drag.StartLocalRotation;
            if (drag.ParentRotationInverse is { } parentInv)
                localRot = drag.StartLocalRotation * parentInv * qDelta * InvertQuat(parentInv);
            else
                localRot = drag.StartLocalRotation * qDelta;
            drag.Object.UpdateTransformDrag(drag.StartLocalPosition, localRot, drag.StartLocalScale);
        }

        _sceneService?.Invalidate();
        glRenderer1.RequestRender();
    }

    private static Vector3D<float> AxisUnit(int axis) => axis == 0 ? Vector3D<float>.UnitX : axis == 1 ? Vector3D<float>.UnitY : Vector3D<float>.UnitZ;

    private static Quaternion<float> InvertQuat(Quaternion<float> q) => new(-q.X, -q.Y, -q.Z, q.W);

    private static float DistanceToSegment(Vector2D<float> p, Vector2D<float> a, Vector2D<float> b)
    {
        float abx = b.X - a.X, aby = b.Y - a.Y;
        float len2 = abx * abx + aby * aby;
        if (len2 < 1e-6f) return MathF.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2;
        t = Math.Clamp(t, 0f, 1f);
        float cx = a.X + abx * t, cy = a.Y + aby * t;
        return MathF.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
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
        // Apply the saved default FOV preference when the viewport camera is created.
        (_drawingService1 as SimpleDrawingService)?.SetCameraFov(
            SettingsService.ClampFov(_viewModel?.DefaultFov ?? SettingsService.DefaultFovValue));
        _drawingServiceLoaded = true;
        IsRendererReady = true;
        RendererReady?.Invoke();
    }
}
