using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.OpenGL;

namespace VirtualPathCore.Graphics.Core;

public class MeshData
{
    public Vertex[] Vertices { get; }
    public uint[] Indices { get; }

    public MeshData(Vertex[] vertices, uint[] indices)
    {
        Vertices = vertices;
        Indices = indices;
    }
}

public class SceneObject : IDisposable
{
    private bool _disposed;

    public SceneObject() { }

    public SceneObject(MeshData meshBlueprint)
    {
        MeshBlueprint = meshBlueprint;
    }

    public string Name { get; set; } = "Object";

    public bool Active { get; set; } = true;

    public Transform Transform { get; } = new();

    public Mesh? Mesh { get; set; }

    public MeshData? MeshBlueprint { get; set; }

    public Material? Material { get; set; }

    public int Layer { get; set; } = 0;

    private readonly Dictionary<string, object> _customProperties = new();

    public T? GetCustomProperty<T>(string name) where T : class
    {
        if (_customProperties.TryGetValue(name, out var value) && value is T result)
            return result;
        return null;
    }

    public void SetCustomProperty<T>(string name, T value) where T : class
    {
        _customProperties[name] = value;
    }

    /// <summary>Copies custom properties into this object. Used by duplication/project restore.</summary>
    public void CopyCustomPropertiesFrom(SceneObject other)
    {
        foreach (var pair in other._customProperties)
            _customProperties[pair.Key] = pair.Value;
    }

    public IReadOnlyDictionary<string, object> CustomProperties => _customProperties;

    public SceneObject? Parent
    {
        get => _parent;
        set
        {
            if (_parent == value) return;
            if (_parent != null) _parent._children.Remove(this);
            _parent = value;
            if (_parent != null) _parent._children.Add(this);
            Transform.Parent = value?.Transform;
        }
    }

    private SceneObject? _parent;
    private readonly List<SceneObject> _children = new();

    public IReadOnlyList<SceneObject> Children => _children;

    public T? GetComponent<T>() where T : class
    {
        if (this is T result) return result;
        return null;
    }

    public T? GetComponentInChildren<T>() where T : class
    {
        if (GetComponent<T>() is T result) return result;
        foreach (var child in _children)
        {
            if (child.GetComponentInChildren<T>() is T childResult) return childResult;
        }
        return null;
    }

    public T? GetComponentInParent<T>() where T : class
    {
        if (_parent == null) return null;
        if (_parent is T result) return result;
        return _parent.GetComponentInParent<T>();
    }

    public void AddChild(SceneObject child)
    {
        child.Parent = this;
    }

    public void RemoveChild(SceneObject child)
    {
        if (child.Parent == this)
        {
            child.Parent = null;
        }
    }

    public void Draw(RenderPipeline pipeline)
    {
        if (!Active || Mesh == null || Material == null) return;

        Matrix4X4<float> worldMatrix = Transform.WorldMatrix;

        pipeline.SetUniform("u_Model", worldMatrix);

        Material.Apply(pipeline);

        Mesh.Draw();
    }

    public virtual void Update(double deltaTime)
    {
        if (!Active) return;

        foreach (var child in _children)
        {
            child.Update(deltaTime);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        // Detach from the scene graph before releasing GPU resources. Without
        // this a disposed child could still be walked by a parent transform.
        if (_parent != null)
            Parent = null;

        Mesh?.Dispose();
        Material?.Dispose();

        foreach (var child in _children.ToArray())
        {
            child.Dispose();
        }

        _children.Clear();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

public class Scene : IDisposable, System.ComponentModel.INotifyPropertyChanged
{
    private bool _disposed;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    public string Name { get; set; } = "Scene";

    private readonly List<SceneObject> _objects = new();
    private readonly object _objectsLock = new();
    private volatile SceneObject[] _snapshot = Array.Empty<SceneObject>();

    public IReadOnlyList<SceneObject> Objects => _snapshot;

    public Camera? MainCamera { get; set; }

    public LightingData Lighting { get; } = new();

    public bool ShowGrid
    {
        get => _showGrid;
        set
        {
            if (_showGrid == value) return;
            _showGrid = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowGrid)));
        }
    }
    private bool _showGrid = true;

    private bool _showTopView;
    public bool ShowTopView
    {
        get => _showTopView;
        set
        {
            if (_showTopView == value) return;
            _showTopView = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowTopView)));
        }
    }

    private bool _showFrontView;
    public bool ShowFrontView
    {
        get => _showFrontView;
        set
        {
            if (_showFrontView == value) return;
            _showFrontView = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowFrontView)));
        }
    }

    private bool _showRightView;
    public bool ShowRightView
    {
        get => _showRightView;
        set
        {
            if (_showRightView == value) return;
            _showRightView = value;
            PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(ShowRightView)));
        }
    }

    public float GridSize { get; set; } = 10.0f;
    public int GridSubdivisions { get; set; } = 10;
    public Vector4D<float> GridColor { get; set; } = new(0.3f, 0.3f, 0.35f, 1.0f);

    public SceneObject CreateObject(string name = "Object")
    {
        var obj = new SceneObject { Name = name };
        lock (_objectsLock) { _objects.Add(obj); _snapshot = _objects.ToArray(); }
        return obj;
    }

    public void RemoveObject(SceneObject obj)
    {
        lock (_objectsLock) { _objects.Remove(obj); _snapshot = _objects.ToArray(); }
        // Do not dispose here: the undo stack may re-add the same object.
        // Scene.Clear() performs the final disposal.
        if (obj.Parent != null)
            obj.Parent.RemoveChild(obj);
    }

    public void AddObject(SceneObject obj)
    {
        lock (_objectsLock)
        {
            if (!_objects.Contains(obj))
            {
                _objects.Add(obj);
                _snapshot = _objects.ToArray();
            }
        }
    }

    public void Clear()
    {
        SceneObject[] toDispose;
        lock (_objectsLock)
        {
            toDispose = _objects.ToArray();
            _objects.Clear();
            _snapshot = Array.Empty<SceneObject>();
        }
        foreach (var obj in toDispose)
        {
            obj.Dispose();
        }
    }

    public void Update(double deltaTime)
    {
        foreach (var obj in _snapshot)
        {
            obj.Update(deltaTime);
        }
    }

    public void Render(RenderPipeline pipeline, Camera camera)
    {
        SceneObject[] snapshot;
        lock (_objectsLock) { snapshot = _objects.ToArray(); }
        foreach (var obj in snapshot)
        {
            if (obj.Active && obj.Mesh != null && obj.Material != null)
            {
                pipeline.SetUniform("u_View", camera.View);
                pipeline.SetUniform("u_Projection", camera.Projection);

                pipeline.SetUniform("u_Model", obj.Transform.WorldMatrix);
                obj.Material.Apply(pipeline);
                obj.Mesh.Draw();
            }
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        Clear();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}