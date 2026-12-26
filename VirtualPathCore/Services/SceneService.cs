using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using Silk.NET.OpenGLES;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Graphics.OpenGL;
using VirtualPathCore.Services.Graph;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public class SceneService
{
    private IGraphicsHost<GL>? _graphicsHost;
    private readonly Scene _scene;

    public Scene Scene => _scene;
    public ObservableCollection<SceneObjectViewModel> SceneObjects { get; } = new();

    /// <summary>Measurement segments and in-progress preview drawn over the viewport.</summary>
    public MeasurementOverlay Measurements { get; } = new();

    private SectionPlaneState _sectionPlane;

    /// <summary>Live clipping plane applied to scene geometry in the PBR shader.</summary>
    public SectionPlaneState SectionPlane
    {
        get => _sectionPlane;
        set
        {
            if (_sectionPlane == value) return;
            _sectionPlane = value;
            RequestRender();
        }
    }

    private RenderQualityState _renderQuality = RenderQualityState.Default;

    /// <summary>
    /// Active render-quality profile (shadow map size, procedural detail, post-processing
    /// and render scale). Updated from settings; the renderer reads it each frame.
    /// </summary>
    public RenderQualityState RenderQuality
    {
        get => _renderQuality;
        set
        {
            if (_renderQuality == value) return;
            _renderQuality = value;
            RenderStateChanged?.Invoke();
            RequestRender();
        }
    }

    private bool _showSelectionDimensions;

    /// <summary>Draw CAD-style width / height / depth dimension lines around the selected object.</summary>
    public bool ShowSelectionDimensions
    {
        get => _showSelectionDimensions;
        set
        {
            if (_showSelectionDimensions == value) return;
            _showSelectionDimensions = value;
            RequestRender();
        }
    }

    private SceneObjectViewModel? _selectedObject;
    public SceneObjectViewModel? SelectedObject
    {
        get => _selectedObject;
        set
        {
            if (ReferenceEquals(_selectedObject, value)) return;
            _selectedObject = value;
            RenderStateChanged?.Invoke();
        }
    }

    /// <summary>Raised when state that affects render batching changes (selection, animation tracks).</summary>
    public event Action? RenderStateChanged;

    /// <summary>Ask the renderer to rebuild cached draw batches (e.g. after keyframe edits).</summary>
    public void InvalidateRenderCache() => RenderStateChanged?.Invoke();

    /// <summary>
    /// True when <paramref name="obj"/> has animation keyframes or inherits motion from an
    /// animated ancestor. Such objects must stay out of static batches so every frame uses
    /// the current pose.
    /// </summary>
    public bool IsAnimatedOrDescendant(SceneObject? obj)
    {
        // Objects tagged "DynamicTransform" (for example playback job markers moved every frame) must be
        // re-rendered from their live transform instead of being baked into static batches.
        for (var current = obj; current != null; current = current.Parent)
        {
            if (current.GetCustomProperty<string>("DynamicTransform") != null)
                return true;
        }
        var animation = Animation;
        if (animation == null)
            return false;
        // AnimationService guards its keyframe map with a lock: the render thread checks this while the UI
        // thread adds / removes / moves keyframes.
        for (var current = obj; current != null; current = current.Parent)
        {
            if (animation.IsAnimated(current))
                return true;
        }
        return false;
    }

    private SceneObjectViewModel? _hoveredObject;

    /// <summary>Object currently under the mouse cursor in the viewport (highlighted on hover).</summary>
    public SceneObjectViewModel? HoveredObject
    {
        get => _hoveredObject;
        set
        {
            if (ReferenceEquals(_hoveredObject, value)) return;
            _hoveredObject = value;
            RequestRender();
        }
    }
    public GizmoMode GizmoMode { get; set; } = GizmoMode.Translate;
    public GizmoSpace GizmoSpace { get; set; } = GizmoSpace.World;

    private AnimationService? _animation;
    public AnimationService? Animation
    {
        get => _animation;
        set
        {
            if (ReferenceEquals(_animation, value)) return;
            _animation = value;
            RenderStateChanged?.Invoke();
        }
    }

    private VisualScriptRuntime? _scriptRuntime;

    /// <summary>Logic-graph runtime attached while visual-script playback is active (or paused).</summary>
    public VisualScriptRuntime? ScriptRuntime
    {
        get => _scriptRuntime;
        set
        {
            if (ReferenceEquals(_scriptRuntime, value)) return;
            _scriptRuntime = value;
            RenderStateChanged?.Invoke();
        }
    }

    /// <summary>Raised when the scene contents or an object property changes.</summary>
    public event Action? SceneChanged;

    public SceneService(IGraphicsHost<GL>? graphicsHost = null)
    {
        _graphicsHost = graphicsHost;
        _scene = new Scene { Name = "MainScene" };
    }

    public void SetHost(IGraphicsHost<GL> host)
    {
        _graphicsHost = host;
    }

    public bool CanCreateObjects => _graphicsHost != null;

    private void RequestRender()
    {
        // Use IRenderSurface instead of the concrete Renderer so headless hosts
        // (the virtual camera) receive redraw requests too.
        if (_graphicsHost is IRenderSurface surface)
            surface.RequestRender();
    }

    /// <summary>Request a redraw without changing scene data.</summary>
    public void Invalidate() => RequestRender();

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        RequestRender();
        if (e.PropertyName is nameof(SceneObjectViewModel.IsSelected)
            or nameof(SceneObjectViewModel.IsExpanded)
            or nameof(SceneObjectViewModel.IsVisibleInTree))
            return;

        SceneChanged?.Invoke();
    }

    private void OnTransformChanged()
    {
        RequestRender();
        SceneChanged?.Invoke();
    }

    private void OnMeshChanged()
    {
        // Regenerated parametric meshes need fresh GPU uploads and rebuilt draw batches.
        RenderStateChanged?.Invoke();
        RequestRender();
        SceneChanged?.Invoke();
    }

    /// <summary>Subscribe a view model (and its descendants) to redraw notifications.</summary>
    public void SubscribeTo(SceneObjectViewModel vm) => Subscribe(vm);

    private void Subscribe(SceneObjectViewModel vm)
    {
        vm.PropertyChanged -= OnViewModelChanged;
        vm.TransformChanged -= OnTransformChanged;
        vm.MeshChanged -= OnMeshChanged;
        vm.PropertyChanged += OnViewModelChanged;
        vm.TransformChanged += OnTransformChanged;
        vm.MeshChanged += OnMeshChanged;
        foreach (var child in vm.Children)
            Subscribe(child);
    }

    private void Unsubscribe(SceneObjectViewModel vm)
    {
        vm.PropertyChanged -= OnViewModelChanged;
        vm.TransformChanged -= OnTransformChanged;
        vm.MeshChanged -= OnMeshChanged;
        foreach (var child in vm.Children)
            Unsubscribe(child);
    }

    public SceneObjectViewModel AddCube(string name = "Cube")
        => AddExisting(SceneObjectViewModel.CreateCube(name));

    public SceneObjectViewModel AddSphere(string name = "Sphere")
        => AddExisting(SceneObjectViewModel.CreateSphere(name));

    public SceneObjectViewModel AddCylinder(string name = "Cylinder")
        => AddExisting(SceneObjectViewModel.CreateCylinder(name));

    public SceneObjectViewModel AddCone(string name = "Cone")
        => AddExisting(SceneObjectViewModel.CreateCone(name));

    public SceneObjectViewModel AddTorus(string name = "Torus")
        => AddExisting(SceneObjectViewModel.CreateTorus(name));

    /// <summary>Add an already-created view model as a scene root.</summary>
    public SceneObjectViewModel AddExisting(SceneObjectViewModel vm)
    {
        vm.Parent?.RemoveChildViewModel(vm);
        vm.SceneObject.Parent = null;

        _scene.AddObject(vm.SceneObject);
        if (!SceneObjects.Contains(vm))
            SceneObjects.Add(vm);

        Subscribe(vm);
        RegisterLightsRecursive(vm);
        RequestRender();
        SceneChanged?.Invoke();
        return vm;
    }

    public SceneObjectViewModel DuplicateObject(SceneObjectViewModel source)
        => AddExisting(source.Clone());

    public void RemoveObject(SceneObjectViewModel vm)
    {
        Unsubscribe(vm);
        UnregisterLightsRecursive(vm);
        Animation?.RemoveKeyframes(vm.SceneObject);

        if (vm.Parent != null)
        {
            vm.Parent.RemoveChildViewModel(vm);
        }
        else
        {
            _scene.RemoveObject(vm.SceneObject);
            SceneObjects.Remove(vm);
        }

        if (SelectedObject == vm)
            SelectedObject = null;

        RequestRender();
        SceneChanged?.Invoke();
    }

    /// <summary>
    /// Move an object under another object (or back to the scene root when
    /// <paramref name="newParent"/> is null). Returns false for a cycle.
    /// </summary>
    public bool ReparentObject(SceneObjectViewModel vm, SceneObjectViewModel? newParent)
    {
        if (newParent == vm || (newParent != null && IsDescendant(newParent, vm)))
            return false;

        if (vm.Parent != null)
            vm.Parent.RemoveChildViewModel(vm);
        else
        {
            _scene.RemoveObject(vm.SceneObject);
            SceneObjects.Remove(vm);
        }

        if (newParent == null)
        {
            _scene.AddObject(vm.SceneObject);
            SceneObjects.Add(vm);
        }
        else
        {
            newParent.AddChildViewModel(vm);
        }

        Subscribe(vm);
        RequestRender();
        SceneChanged?.Invoke();
        return true;
    }

    private static bool IsDescendant(SceneObjectViewModel candidate, SceneObjectViewModel ancestor)
    {
        for (var current = candidate.Parent; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }
        return false;
    }

    private void RegisterLight(SceneObjectViewModel vm)
    {
        var light = vm.SceneObject.GetCustomProperty<Light>("Light");
        if (light == null)
            return;

        switch (light)
        {
            case DirectionalLight directional:
                _scene.Lighting.DirectionalLight = directional;
                break;
            case PointLight point when !_scene.Lighting.PointLights.Contains(point):
                _scene.Lighting.PointLights.Add(point);
                break;
            case SpotLight spot when !_scene.Lighting.SpotLights.Contains(spot):
                _scene.Lighting.SpotLights.Add(spot);
                break;
        }
    }

    private void RegisterLightsRecursive(SceneObjectViewModel vm)
    {
        RegisterLight(vm);
        foreach (var child in vm.Children)
            RegisterLightsRecursive(child);
    }

    private void UnregisterLight(SceneObjectViewModel vm)
    {
        var light = vm.SceneObject.GetCustomProperty<Light>("Light");
        if (light == null)
            return;

        switch (light)
        {
            case DirectionalLight directional when ReferenceEquals(_scene.Lighting.DirectionalLight, directional):
                _scene.Lighting.DirectionalLight = null;
                break;
            case PointLight point:
                _scene.Lighting.PointLights.Remove(point);
                break;
            case SpotLight spot:
                _scene.Lighting.SpotLights.Remove(spot);
                break;
        }
    }

    private void UnregisterLightsRecursive(SceneObjectViewModel vm)
    {
        UnregisterLight(vm);
        foreach (var child in vm.Children)
            UnregisterLightsRecursive(child);
    }

    public void Clear()
    {
        foreach (var vm in SceneObjects)
            Unsubscribe(vm);

        _scene.Clear();
        _scene.Lighting.DirectionalLight = null;
        _scene.Lighting.PointLights.Clear();
        _scene.Lighting.SpotLights.Clear();
        _scene.Lighting.Ambient = new AmbientLight();
        SceneObjects.Clear();
        SelectedObject = null;
        _hoveredObject = null;
        Animation = null;
        ScriptRuntime = null;
        Measurements.Clear();
        RequestRender();
        SceneChanged?.Invoke();
    }
}
