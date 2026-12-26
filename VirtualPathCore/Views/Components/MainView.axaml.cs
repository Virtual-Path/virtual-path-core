using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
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

    private readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    private int _fpsFrames;
    private double _fps;
    private DispatcherTimer? _statsTimer;
    private DispatcherTimer? _overlayTimer;
    private long _lastMeasureHoverTick;

    public bool IsRendererReady { get; private set; }
    public Action? RendererReady;
    public SimpleDrawingService? DrawingService => _drawingService1 as SimpleDrawingService;

    private sealed class GizmoDragState
    {
        public SceneObjectViewModel Object = null!;
        public int Axis;
        public GizmoMode Mode;
        public GizmoSpace Space;
        public Vector3D<float> AxisUnit;
        public bool IsPlane;
        public Vector3D<float> PlaneU;
        public Vector3D<float> PlaneV;
        public Vector3D<float> StartWorldPosition;
        public Vector3D<float> StartLocalPosition;
        public Quaternion<float> StartLocalRotation;
        public Vector3D<float> StartLocalScale;
        public Vector2D<float> OriginScreen;
        public Vector2D<float> AxisScreen;
        public float GizmoScale;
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
        glRenderer1.OnRender += d =>
        {
            _drawingService1.Render(d);
            _fpsFrames++;
        };

        AttachedToVisualTree += (_, _) =>
        {
            StartStatsTimer();
            StartOverlayTimer();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            StopStatsTimer();
            _overlayTimer?.Stop();
        };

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
            _viewModel?.PreviewMeasurePoint(null, null);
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
            _viewModel.CameraPoseRequested -= OnCameraPoseRequested;
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            _viewModel.CaptureFrameProvider = null;
        }

        _viewModel = DataContext as MainViewModel;
        if (_viewModel == null)
            return;

        _viewModel.FrameRequested += OnFrameRequested;
        _viewModel.ResetCameraRequested += OnResetCameraRequested;
        _viewModel.IndustrialSceneGenerated += OnIndustrialSceneGenerated;
        _viewModel.CameraPoseRequested += OnCameraPoseRequested;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.CaptureFrameProvider = CaptureFrameAsync;

        _sceneService = _viewModel.SceneService;
        glRenderer1.MsaaSamples = _viewModel.MsaaSamples;
        glRenderer1.RenderScale = _viewModel.RenderScale;
        glRenderer1.PostProcessingEnabled = _viewModel.PostProcessingEnabled;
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

        if (e.PropertyName == nameof(MainViewModel.RenderScale) && _viewModel != null)
            glRenderer1.RenderScale = _viewModel.RenderScale;

        if (e.PropertyName == nameof(MainViewModel.PostProcessingEnabled) && _viewModel != null)
            glRenderer1.PostProcessingEnabled = _viewModel.PostProcessingEnabled;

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

    private void StartStatsTimer()
    {
        if (_statsTimer == null)
        {
            _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            _statsTimer.Tick += (_, _) => UpdateRenderStats();
        }
        _fpsWatch.Restart();
        _fpsFrames = 0;
        _statsTimer.Start();
        UpdateRenderStats();
    }

    private void StopStatsTimer() => _statsTimer?.Stop();

    /// <summary>Refresh the viewport render stats overlay (FPS, draw calls, scene counts).</summary>
    private void UpdateRenderStats()
    {
        if (_viewModel == null) return;

        double elapsed = _fpsWatch.Elapsed.TotalSeconds;
        if (elapsed >= 0.25)
        {
            _fps = _fpsFrames / elapsed;
            _fpsFrames = 0;
            _fpsWatch.Restart();
        }

        var sceneStats = SceneStatistics.Compute(_viewModel.SceneObjects);
        int drawCalls = DrawingService?.LastFrameDrawCalls ?? 0;
        _viewModel.RenderStatsText = RenderStatsFormatter.Format(
            _fps, drawCalls, sceneStats, key => LocalizationService.Instance[key]);
    }

    private void StartOverlayTimer()
    {
        if (_overlayTimer == null)
        {
            _overlayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            _overlayTimer.Tick += (_, _) =>
            {
                UpdateMeasureOverlay();
                UpdateDimensionOverlay();
            };
        }
        _overlayTimer.Start();
    }

    /// <summary>Keep CAD width / height / depth labels anchored to the selected object's dimension lines.</summary>
    private void UpdateDimensionOverlay()
    {
        if (_viewModel == null || DrawingService == null)
            return;
        var selected = _viewModel.SelectedObject;
        if (!_viewModel.ShowDimensions || selected == null || PickingService.GetWorldBounds(selected) is not { } bounds)
        {
            DimXLabel.IsVisible = false;
            DimYLabel.IsVisible = false;
            DimZLabel.IsVisible = false;
            return;
        }

        var camera = DrawingService.Camera;
        float width = ViewWidth;
        float height = ViewHeight;
        var lines = DimensionGeometry.ForBounds(bounds);
        var L = LocalizationService.Instance;
        PlaceDimensionLabel(DimXLabel, DimXText, lines[0], $"{L["DimWidth"]} {UnitService.Format(bounds.Size.X)}", camera, width, height);
        PlaceDimensionLabel(DimYLabel, DimYText, lines[1], $"{L["DimHeight"]} {UnitService.Format(bounds.Size.Y)}", camera, width, height);
        PlaceDimensionLabel(DimZLabel, DimZText, lines[2], $"{L["DimDepth"]} {UnitService.Format(bounds.Size.Z)}", camera, width, height);
    }

    private static void PlaceDimensionLabel(Border label, TextBlock text, DimensionLine line, string value,
        VirtualPathCore.Graphics.Core.Camera camera, float width, float height)
    {
        var projected = PickingService.Project(line.Midpoint, camera, width, height);
        if (projected == null)
        {
            label.IsVisible = false;
            return;
        }
        text.Text = value;
        label.IsVisible = true;
        Canvas.SetLeft(label, projected.Value.X + 8);
        Canvas.SetTop(label, projected.Value.Y - 22);
    }

    /// <summary>Keep measurement labels and the live distance preview anchored to world points.</summary>
    private void UpdateMeasureOverlay()
    {
        if (_viewModel == null || DrawingService == null) return;
        var overlay = _sceneService?.Measurements;
        bool anyPending = overlay?.HasPending == true;
        if (!_viewModel.IsMeasureMode && _viewModel.Measurements.Count == 0 && !anyPending)
        {
            if (MeasurePendingLabel.IsVisible)
                MeasurePendingLabel.IsVisible = false;
            return;
        }

        var camera = DrawingService.Camera;
        double width = ViewWidth;
        double height = ViewHeight;
        foreach (var entry in _viewModel.Measurements)
            entry.UpdateScreen(PickingService.Project(entry.Midpoint, camera, (float)width, (float)height));

        if (_viewModel.IsMeasureMode && overlay?.PendingA is { } a && overlay.PreviewB is { } b)
        {
            var projected = PickingService.Project((a + b) * 0.5f, camera, (float)width, (float)height);
            if (projected != null)
            {
                MeasurePendingLabel.IsVisible = true;
                MeasurePendingText.Text = UnitService.Format(Vector3D.Distance(a, b));
                Canvas.SetLeft(MeasurePendingLabel, projected.Value.X + 12);
                Canvas.SetTop(MeasurePendingLabel, projected.Value.Y - 30);
            }
            else
            {
                MeasurePendingLabel.IsVisible = false;
            }
        }
        else
        {
            MeasurePendingLabel.IsVisible = false;
        }
    }

    private void OnFrameRequested(Silk.NET.Maths.Vector3D<float> target)
        => DrawingService?.FrameOn(target);

    private void OnResetCameraRequested()
        => DrawingService?.ResetView();

    private void OnIndustrialSceneGenerated(SceneCameraPreset preset) => ApplyCameraPreset(preset);

    private void OnCameraPoseRequested(SceneCameraPreset preset) => ApplyCameraPreset(preset);

    private void ApplyCameraPreset(SceneCameraPreset preset)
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

        // Playback mode pauses editing: no gizmo drags or measurements, a plain click picks a station (see release).
        if (_viewModel.IsPlaybackMode)
            return;

        if (!_viewModel.IsMeasureMode && TryBeginGizmoDrag(pos))
        {
            // Gizmo drag takes priority over orbiting; orbit is suspended until release.
            e.Handled = false;
        }
    }

    private void OnViewportPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_viewModel == null || _sceneService == null || DrawingService == null)
            return;
        if (_viewModel.IsPlaybackMode)
            return;
        var pos = e.GetPosition(glRenderer1);

        if (_gizmoDrag != null)
        {
            UpdateGizmoDrag(pos, e.KeyModifiers);
            return;
        }

        if (_pointerPressed)
            return;

        if (_viewModel.IsMeasureMode)
        {
            long tick = Environment.TickCount64;
            if (tick - _lastMeasureHoverTick < 40) return;
            _lastMeasureHoverTick = tick;
            var preview = SnapPicking.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
            _viewModel.PreviewMeasurePoint(preview?.Point, preview?.Kind);
            return;
        }

        long now = Environment.TickCount64;
        if (now - _lastHoverTick < 70) return;
        _lastHoverTick = now;
        var hit = PickingService.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
        // Nested equipment-model parts resolve to their station body so hover highlights / selects the station.
        var hovered = _viewModel.MapHitToSelectionTarget(hit?.Object);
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

        if (_viewModel.IsPlaybackMode)
        {
            // Playback: a click selects the station under the cursor for the KPI panel (views are not edited).
            var stationHit = PickingService.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
            _viewModel.SelectPlaybackStationFromObject(stationHit?.Object);
            glRenderer1.RequestRender();
            return;
        }

        if (_viewModel.IsMeasureMode)
        {
            var snap = SnapPicking.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
            if (snap != null)
            {
                _viewModel.CommitMeasurePoint(snap.Value.Point, snap.Value.Kind);
                // Refresh preview immediately so the next segment starts at the cursor.
                _viewModel.PreviewMeasurePoint(snap.Value.Point, snap.Value.Kind);
            }
            glRenderer1.RequestRender();
            return;
        }

        var hit = PickingService.Pick(_sceneService, DrawingService.Camera, ViewWidth, ViewHeight, (float)pos.X, (float)pos.Y);
        if (hit != null && _viewModel.MapHitToSelectionTarget(hit.Value.Object) is { } target)
        {
            if ((e.KeyModifiers & KeyModifiers.Control) != 0)
            {
                var selection = _viewModel.SelectedObjects.ToList();
                if (!selection.Contains(target))
                    selection.Add(target);
                else
                    selection.Remove(target);
                _viewModel.SetSelection(selection);
            }
            else
            {
                _viewModel.SetSelectedObject(target);
                if (_pressClickCount >= 2)
                    _viewModel.FrameSelectedCommand.Execute(null);
            }
        }
        else if (_pressClickCount < 2 && (e.KeyModifiers & KeyModifiers.Control) == 0)
        {
            _viewModel.SetSelectedObject(null);
        }
        glRenderer1.RequestRender();
    }

    private bool TryBeginGizmoDrag(Point pos)
    {
        if (_viewModel == null || _viewModel.IsPlaybackMode)
            return false;
        if (_viewModel.SelectedObject is not { } vm || !vm.IsVisible || _sceneService == null)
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
        var space = _sceneService.GizmoSpace;
        var axes = GizmoMath.GetAxes(vm.SceneObject.Transform.WorldMatrix, space, mode);
        float half = 0.5f * scale;
        var pointer = new Vector2D<float>((float)pos.X, (float)pos.Y);

        Quaternion<float>? parentInv = null;
        if (vm.Parent != null)
        {
            var pm = vm.Parent.SceneObject.Transform.WorldMatrix;
            var rotM = new Matrix4X4<float>(pm.M11, pm.M12, pm.M13, 0, pm.M21, pm.M22, pm.M23, 0, pm.M31, pm.M32, pm.M33, 0, 0, 0, 0, 1);
            parentInv = GizmoMath.Invert(Quaternion<float>.CreateFromRotationMatrix(rotM));
        }

        // Plane handles (translate only) take priority over the axis arrows.
        if (mode == GizmoMode.Translate)
        {
            int[][] planes = { new[] { 0, 1 }, new[] { 0, 2 }, new[] { 1, 2 } };
            int bestA = -1, bestB = -1;
            float bestPlaneDistance = 6f;
            foreach (var plane in planes)
            {
                var u = axes[plane[0]];
                var v = axes[plane[1]];
                var quad = new List<Vector2D<float>>(4);
                bool visible = true;
                foreach (var (su, sv) in new[]
                         {
                             (GizmoMath.PlaneInner, GizmoMath.PlaneInner),
                             (GizmoMath.PlaneOuter, GizmoMath.PlaneInner),
                             (GizmoMath.PlaneOuter, GizmoMath.PlaneOuter),
                             (GizmoMath.PlaneInner, GizmoMath.PlaneOuter)
                         })
                {
                    var projected = PickingService.Project(worldPos + u * (su * scale) + v * (sv * scale), camera, ViewWidth, ViewHeight);
                    if (projected == null)
                    {
                        visible = false;
                        break;
                    }
                    quad.Add(projected.Value);
                }
                if (!visible) continue;
                // Edge-on plane handles collapse to a line on screen; ignore them so
                // they don't steal clicks from the axis arrows they overlap.
                if (GizmoMath.PolygonArea(quad) < 30f) continue;
                float d = GizmoMath.PointInPolygon(pointer, quad) ? 0f : GizmoMath.DistanceToPolygon(pointer, quad);
                if (d < bestPlaneDistance)
                {
                    bestPlaneDistance = d;
                    bestA = plane[0];
                    bestB = plane[1];
                }
            }

            if (bestA >= 0)
            {
                _gizmoDrag = new GizmoDragState
                {
                    Object = vm,
                    Axis = bestA,
                    Mode = mode,
                    Space = space,
                    AxisUnit = axes[bestA],
                    IsPlane = true,
                    PlaneU = axes[bestA],
                    PlaneV = axes[bestB],
                    StartWorldPosition = worldPos,
                    StartLocalPosition = vm.SceneObject.Transform.Position,
                    StartLocalRotation = vm.SceneObject.Transform.Rotation,
                    StartLocalScale = vm.SceneObject.Transform.Scale,
                    OriginScreen = origin2D.Value,
                    GizmoScale = scale,
                    ParentRotationInverse = parentInv
                };
                vm.BeginTransformDrag();
                service.SuspendOrbit(true);
                return true;
            }
        }

        int bestAxis = -1;
        float bestDistance = 11f;
        Vector2D<float> bestAxisScreen = default;
        float bestPxLength = 0f;

        for (int axis = 0; axis < 3; axis++)
        {
            if (mode == GizmoMode.Rotate)
            {
                float radius = 0.6f * scale;
                var u = axes[(axis + 1) % 3];
                var v = axes[(axis + 2) % 3];
                const int segments = 40;
                Vector2D<float>? prev = null;
                for (int i = 0; i <= segments; i++)
                {
                    float a = i * 2f * MathF.PI / segments;
                    var p = worldPos + (u * MathF.Cos(a) + v * MathF.Sin(a)) * radius;
                    var p2 = PickingService.Project(p, camera, ViewWidth, ViewHeight);
                    if (p2 != null && prev != null)
                    {
                        float d = GizmoMath.DistanceToSegment(pointer, prev.Value, p2.Value);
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
                var tipWorld = worldPos + axes[axis] * half;
                var tip2D = PickingService.Project(tipWorld, camera, ViewWidth, ViewHeight);
                if (tip2D == null) continue;
                float d = GizmoMath.DistanceToSegment(pointer, origin2D.Value, tip2D.Value);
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

        var axisUnit = axes[bestAxis];
        if (mode != GizmoMode.Rotate && bestPxLength < 0.5f) return false;

        float rotationSign = mode == GizmoMode.Rotate ? (Vector3D.Dot(axisUnit, camera.Front) >= 0 ? 1f : -1f) : 1f;

        _gizmoDrag = new GizmoDragState
        {
            Object = vm,
            Axis = bestAxis,
            Mode = mode,
            Space = space,
            AxisUnit = axisUnit,
            StartWorldPosition = worldPos,
            StartLocalPosition = vm.SceneObject.Transform.Position,
            StartLocalRotation = vm.SceneObject.Transform.Rotation,
            StartLocalScale = vm.SceneObject.Transform.Scale,
            OriginScreen = origin2D.Value,
            AxisScreen = bestAxisScreen,
            GizmoScale = scale,
            WorldPerPixel = mode == GizmoMode.Rotate ? 1f : half / MathF.Max(1e-4f, bestPxLength),
            RotationSign = rotationSign,
            ParentRotationInverse = parentInv
        };
        vm.BeginTransformDrag();
        service.SuspendOrbit(true);
        return true;
    }

    private void UpdateGizmoDrag(Point pos, KeyModifiers modifiers)
    {
        var drag = _gizmoDrag;
        if (drag == null) return;

        bool snap = (_viewModel?.GizmoSnapEnabled ?? false) || (modifiers & KeyModifiers.Control) != 0;
        var deltaPx = new Vector2D<float>((float)(pos.X - _pressPoint.X), (float)(pos.Y - _pressPoint.Y));
        var camera = DrawingService!.Camera;

        if (drag.Mode == GizmoMode.Translate)
        {
            Vector3D<float> newWorld;
            if (drag.IsPlane)
            {
                float half = 0.5f * drag.GizmoScale;
                var pu = PickingService.Project(drag.StartWorldPosition + drag.PlaneU * half, camera, ViewWidth, ViewHeight);
                var pv = PickingService.Project(drag.StartWorldPosition + drag.PlaneV * half, camera, ViewWidth, ViewHeight);
                if (pu == null || pv == null) return;
                if (!GizmoMath.TrySolvePlane(deltaPx, pu.Value - drag.OriginScreen, pv.Value - drag.OriginScreen, out float u, out float v))
                    return;
                float du = u * half, dv = v * half;
                if (snap)
                {
                    du = GizmoMath.SnapValue(du, GizmoMath.TranslateSnap);
                    dv = GizmoMath.SnapValue(dv, GizmoMath.TranslateSnap);
                }
                newWorld = drag.StartWorldPosition + drag.PlaneU * du + drag.PlaneV * dv;
            }
            else
            {
                float along = GizmoMath.ProjectDeltaOnAxis(deltaPx, drag.AxisScreen);
                float distance = along * drag.WorldPerPixel;
                if (snap)
                    distance = GizmoMath.SnapValue(distance, GizmoMath.TranslateSnap);
                newWorld = drag.StartWorldPosition + drag.AxisUnit * distance;
            }

            var localPos = drag.Object.Parent != null
                ? Vector3D.Transform(newWorld, drag.Object.Parent.SceneObject.Transform.WorldMatrix.Invert())
                : newWorld;
            drag.Object.UpdateTransformDrag(localPos, drag.StartLocalRotation, drag.StartLocalScale);
        }
        else if (drag.Mode == GizmoMode.Scale)
        {
            float len = MathF.Sqrt(drag.AxisScreen.X * drag.AxisScreen.X + drag.AxisScreen.Y * drag.AxisScreen.Y);
            if (len < 1e-4f) return;
            float along = GizmoMath.ProjectDeltaOnAxis(deltaPx, drag.AxisScreen);
            float factor = 1f + along / MathF.Max(1f, len);
            var s = GizmoMath.ScaleAxis(drag.StartLocalScale, drag.Axis, factor, snap);
            drag.Object.UpdateTransformDrag(drag.StartLocalPosition, drag.StartLocalRotation, s);
        }
        else
        {
            float startAngle = MathF.Atan2((float)_pressPoint.Y - drag.OriginScreen.Y, (float)_pressPoint.X - drag.OriginScreen.X);
            float currentAngle = MathF.Atan2((float)pos.Y - drag.OriginScreen.Y, (float)pos.X - drag.OriginScreen.X);
            float delta = GizmoMath.RotationDelta(startAngle, currentAngle, drag.RotationSign, snap);
            var localRot = GizmoMath.ComputeLocalRotation(
                drag.StartLocalRotation, drag.Axis, drag.AxisUnit, delta, drag.Space, drag.ParentRotationInverse);
            drag.Object.UpdateTransformDrag(drag.StartLocalPosition, localRot, drag.StartLocalScale);
        }

        _sceneService?.Invalidate();
        glRenderer1.RequestRender();
    }

    /// <summary>How long an export waits for the render thread to service a capture before reporting "no frame".</summary>
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Capture the current viewport depth buffer and colour attachment for export. The GL read-back runs on the
    /// render thread (the OpenGL context is not current on the UI thread); returns null when the renderer is not
    /// ready or does not service the request in time.
    /// </summary>
    public async Task<CameraCapture?> CaptureFrameAsync()
    {
        if (!IsRendererReady || DrawingService == null)
            return null;
        Task<CameraCapture?> capture = glRenderer1.RunOnRenderThreadAsync(CaptureFrameOnRenderThread);
        Task finished = await Task.WhenAny(capture, Task.Delay(CaptureTimeout)).ConfigureAwait(true);
        if (!ReferenceEquals(finished, capture))
            return null;
        try
        {
            return await capture.ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[MainView] Viewport capture failed: {ex.Message}");
            return null;
        }
    }

    /// <summary>Runs on the render thread (GL context current): read depth / colour and build the intrinsics JSON.</summary>
    private CameraCapture? CaptureFrameOnRenderThread()
    {
        var service = DrawingService;
        if (service == null)
            return null;
        int width = glRenderer1.SceneWidth;
        int height = glRenderer1.SceneHeight;
        if (width <= 0 || height <= 0)
            return null;
        var depth = glRenderer1.ReadDepthNormalized();
        if (depth == null)
            return null;
        var rgba = glRenderer1.ReadColorRgba();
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
