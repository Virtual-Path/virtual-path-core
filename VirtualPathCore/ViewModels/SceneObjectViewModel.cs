using System;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;

namespace VirtualPathCore.ViewModels;

public partial class SceneObjectViewModel : ObservableObject
{
    private readonly SceneObject _sceneObject;

    public SceneObject SceneObject => _sceneObject;

    public Action? TransformChanged { get; set; }

    private void NotifyTransformChanged()
    {
        UpdateLightPosition();
        TransformChanged?.Invoke();
        OnPropertyChanged(nameof(PositionX));
        OnPropertyChanged(nameof(PositionY));
        OnPropertyChanged(nameof(PositionZ));
        OnPropertyChanged(nameof(ScaleX));
        OnPropertyChanged(nameof(ScaleY));
        OnPropertyChanged(nameof(ScaleZ));
        OnPropertyChanged(nameof(RotationX));
        OnPropertyChanged(nameof(RotationY));
        OnPropertyChanged(nameof(RotationZ));
    }

    [ObservableProperty]
    private bool _isExpanded = true;

    [ObservableProperty]
    private bool _isVisibleInTree = true;

    [ObservableProperty]
    private bool _isSelected;

    public string Name
    {
        get => _sceneObject.Name;
        set
        {
            _sceneObject.Name = value;
            OnPropertyChanged();
        }
    }

    public bool IsVisible
    {
        get => _sceneObject.Active;
        set
        {
            _sceneObject.Active = value;
            OnPropertyChanged();
        }
    }

    public ObservableCollection<SceneObjectViewModel> Children { get; } = new();

    /// <summary>Parent in the editor hierarchy, or null for a scene root.</summary>
    public SceneObjectViewModel? Parent { get; private set; }

    public Light? Light => _sceneObject.GetCustomProperty<Light>("Light");

    public float PositionX
    {
        get => _sceneObject.Transform.Position.X;
        set
        {
            var old = CaptureTransform();
            var p = _sceneObject.Transform.Position;
            _sceneObject.Transform.Position = new Vector3D<float>(value, p.Y, p.Z);
            OnPropertyChanged();
            NotifyTransformChanged();
            UpdateLightPosition();
            RecordTransform(old);
        }
    }

    public float PositionY
    {
        get => _sceneObject.Transform.Position.Y;
        set
        {
            var old = CaptureTransform();
            var p = _sceneObject.Transform.Position;
            _sceneObject.Transform.Position = new Vector3D<float>(p.X, value, p.Z);
            OnPropertyChanged();
            NotifyTransformChanged();
            UpdateLightPosition();
            RecordTransform(old);
        }
    }

    public float PositionZ
    {
        get => _sceneObject.Transform.Position.Z;
        set
        {
            var old = CaptureTransform();
            var p = _sceneObject.Transform.Position;
            _sceneObject.Transform.Position = new Vector3D<float>(p.X, p.Y, value);
            OnPropertyChanged();
            NotifyTransformChanged();
            UpdateLightPosition();
            RecordTransform(old);
        }
    }

    private (Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale) CaptureTransform()
        => (_sceneObject.Transform.Position, _sceneObject.Transform.Rotation, _sceneObject.Transform.Scale);

    private void RecordTransform((Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale) old)
    {
        if (!UndoRedoManager.Instance.RecordingEnabled)
            return;

        var transform = _sceneObject.Transform;
        UndoRedoManager.Instance.Record(new TransformChangeCommand(
            _sceneObject,
            old.position, transform.Position,
            old.rotation, transform.Rotation,
            old.scale, transform.Scale));
    }

    private void UpdateLightPosition()
    {
        if (_sceneObject.GetCustomProperty<Light>("Light") is PointLight point)
            point.Position = _sceneObject.Transform.Position;
    }

    public float ScaleX
    {
        get => _sceneObject.Transform.Scale.X;
        set
        {
            var old = CaptureTransform();
            var s = _sceneObject.Transform.Scale;
            _sceneObject.Transform.Scale = new Vector3D<float>(value, s.Y, s.Z);
            OnPropertyChanged();
            NotifyTransformChanged();
            RecordTransform(old);
        }
    }

    public float ScaleY
    {
        get => _sceneObject.Transform.Scale.Y;
        set
        {
            var old = CaptureTransform();
            var s = _sceneObject.Transform.Scale;
            _sceneObject.Transform.Scale = new Vector3D<float>(s.X, value, s.Z);
            OnPropertyChanged();
            NotifyTransformChanged();
            RecordTransform(old);
        }
    }

    public float ScaleZ
    {
        get => _sceneObject.Transform.Scale.Z;
        set
        {
            var old = CaptureTransform();
            var s = _sceneObject.Transform.Scale;
            _sceneObject.Transform.Scale = new Vector3D<float>(s.X, s.Y, value);
            OnPropertyChanged();
            NotifyTransformChanged();
            RecordTransform(old);
        }
    }

    private const float RadToDeg = 180f / MathF.PI;
    private const float DegToRad = MathF.PI / 180f;

    public float RotationX
    {
        get => _sceneObject.Transform.Rotation.ToEulerAngles().X * RadToDeg;
        set
        {
            SetEuler(value, null, null);
            NotifyTransformChanged();
        }
    }

    public float RotationY
    {
        get => _sceneObject.Transform.Rotation.ToEulerAngles().Y * RadToDeg;
        set
        {
            SetEuler(null, value, null);
            NotifyTransformChanged();
        }
    }

    public float RotationZ
    {
        get => _sceneObject.Transform.Rotation.ToEulerAngles().Z * RadToDeg;
        set
        {
            SetEuler(null, null, value);
            NotifyTransformChanged();
        }
    }

    private void SetEuler(float? pitchDegrees, float? yawDegrees, float? rollDegrees)
    {
        var old = CaptureTransform();
        var euler = _sceneObject.Transform.Rotation.ToEulerAngles();
        var pitch = pitchDegrees ?? euler.X * RadToDeg;
        var yaw = yawDegrees ?? euler.Y * RadToDeg;
        var roll = rollDegrees ?? euler.Z * RadToDeg;

        _sceneObject.Transform.Rotation = new Vector3D<float>(
            pitch * DegToRad, yaw * DegToRad, roll * DegToRad).ToQuaternion();
        OnPropertyChanged(nameof(RotationX));
        OnPropertyChanged(nameof(RotationY));
        OnPropertyChanged(nameof(RotationZ));
        RecordTransform(old);
    }

    public float Metallic
    {
        get => _sceneObject.Material?.Metallic ?? 0.0f;
        set
        {
            if (_sceneObject.Material != null)
            {
                var old = CaptureMaterial();
                _sceneObject.Material.Metallic = value;
                OnPropertyChanged();
                RecordMaterial(old);
            }
        }
    }

    public float Roughness
    {
        get => _sceneObject.Material?.Roughness ?? 1.0f;
        set
        {
            if (_sceneObject.Material != null)
            {
                var old = CaptureMaterial();
                _sceneObject.Material.Roughness = value;
                OnPropertyChanged();
                RecordMaterial(old);
            }
        }
    }

    public float AlbedoR
    {
        get => _sceneObject.Material?.Albedo.X ?? 1.0f;
        set
        {
            if (_sceneObject.Material != null)
            {
                var old = CaptureMaterial();
                var a = _sceneObject.Material.Albedo;
                _sceneObject.Material.Albedo = new Vector4D<float>(value, a.Y, a.Z, a.W);
                OnPropertyChanged();
                RecordMaterial(old);
            }
        }
    }

    public float AlbedoG
    {
        get => _sceneObject.Material?.Albedo.Y ?? 1.0f;
        set
        {
            if (_sceneObject.Material != null)
            {
                var old = CaptureMaterial();
                var a = _sceneObject.Material.Albedo;
                _sceneObject.Material.Albedo = new Vector4D<float>(a.X, value, a.Z, a.W);
                OnPropertyChanged();
                RecordMaterial(old);
            }
        }
    }

    public float AlbedoB
    {
        get => _sceneObject.Material?.Albedo.Z ?? 1.0f;
        set
        {
            if (_sceneObject.Material != null)
            {
                var old = CaptureMaterial();
                var a = _sceneObject.Material.Albedo;
                _sceneObject.Material.Albedo = new Vector4D<float>(a.X, a.Y, value, a.W);
                OnPropertyChanged();
                RecordMaterial(old);
            }
        }
    }

    private (Vector4D<float> albedo, float metallic, float roughness) CaptureMaterial()
    {
        var material = _sceneObject.Material!;
        return (material.Albedo, material.Metallic, material.Roughness);
    }

    private void RecordMaterial((Vector4D<float> albedo, float metallic, float roughness) old)
    {
        if (!UndoRedoManager.Instance.RecordingEnabled || _sceneObject.Material == null)
            return;

        var material = _sceneObject.Material;
        UndoRedoManager.Instance.Record(new MaterialChangeCommand(
            material,
            old.albedo, material.Albedo,
            old.metallic, material.Metallic,
            old.roughness, material.Roughness));
    }

    // Texture file path properties
    public string? AlbedoMapPath
    {
        get => _sceneObject.Material?.AlbedoMapPath;
        set
        {
            if (_sceneObject.Material != null)
            {
                _sceneObject.Material.AlbedoMapPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasAlbedoMap));
            }
        }
    }

    public string? NormalMapPath
    {
        get => _sceneObject.Material?.NormalMapPath;
        set
        {
            if (_sceneObject.Material != null)
            {
                _sceneObject.Material.NormalMapPath = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasNormalMap));
            }
        }
    }

    public bool HasAlbedoMap => !string.IsNullOrEmpty(AlbedoMapPath);
    public bool HasNormalMap => !string.IsNullOrEmpty(NormalMapPath);

    public bool IsLight => _sceneObject.GetCustomProperty<Light>("Light") != null;

    public SceneObjectViewModel(SceneObject sceneObject)
    {
        _sceneObject = sceneObject;
        foreach (var child in sceneObject.Children)
        {
            var childVm = new SceneObjectViewModel(child) { Parent = this };
            Children.Add(childVm);
        }
    }

    public void AddChildViewModel(SceneObjectViewModel child)
    {
        if (child == this || IsAncestor(child))
            throw new InvalidOperationException("An object cannot be parented to itself or one of its descendants.");
        if (Children.Contains(child))
            return;

        child.Parent?.RemoveChildViewModel(child);
        _sceneObject.AddChild(child.SceneObject);
        child.Parent = this;
        Children.Add(child);
        OnPropertyChanged(nameof(Children));
    }

    private bool IsAncestor(SceneObjectViewModel candidate)
    {
        for (var current = this; current != null; current = current.Parent)
        {
            if (ReferenceEquals(current, candidate))
                return true;
        }
        return false;
    }

    public void RemoveChildViewModel(SceneObjectViewModel child)
    {
        if (!Children.Contains(child))
            return;

        _sceneObject.RemoveChild(child.SceneObject);
        child.Parent = null;
        Children.Remove(child);
        OnPropertyChanged(nameof(Children));
    }

    public SceneObjectViewModel Clone()
    {
        var blueprint = _sceneObject.MeshBlueprint == null
            ? null
            : new MeshData(
                (Vertex[])_sceneObject.MeshBlueprint.Vertices.Clone(),
                (uint[])_sceneObject.MeshBlueprint.Indices.Clone());

        var clone = blueprint == null ? new SceneObject() : new SceneObject(blueprint);
        clone.Name = _sceneObject.Name + "_copy";
        clone.Active = _sceneObject.Active;
        clone.Material = _sceneObject.Material?.Clone();

        clone.Transform.Position = _sceneObject.Transform.Position;
        clone.Transform.Rotation = _sceneObject.Transform.Rotation;
        clone.Transform.Scale = _sceneObject.Transform.Scale;
        clone.CopyCustomPropertiesFrom(_sceneObject);

        if (clone.GetCustomProperty<Light>("Light") is { } light)
            clone.SetCustomProperty("Light", light.Clone());

        var cloneVm = new SceneObjectViewModel(clone);
        foreach (var child in Children)
            cloneVm.AddChildViewModel(child.Clone());

        return cloneVm;
    }

    public void Refresh()
    {
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(IsVisible));
        OnPropertyChanged(nameof(PositionX));
        OnPropertyChanged(nameof(PositionY));
        OnPropertyChanged(nameof(PositionZ));
        OnPropertyChanged(nameof(RotationX));
        OnPropertyChanged(nameof(RotationY));
        OnPropertyChanged(nameof(RotationZ));
        OnPropertyChanged(nameof(ScaleX));
        OnPropertyChanged(nameof(ScaleY));
        OnPropertyChanged(nameof(ScaleZ));
        OnPropertyChanged(nameof(Metallic));
        OnPropertyChanged(nameof(Roughness));
        OnPropertyChanged(nameof(AlbedoR));
        OnPropertyChanged(nameof(AlbedoG));
        OnPropertyChanged(nameof(AlbedoB));
        NotifyTransformChanged();
    }

    // ---------- Interactive gizmo drag ----------

    public Vector3D<float> WorldPosition
    {
        get
        {
            var m = _sceneObject.Transform.WorldMatrix;
            return new Vector3D<float>(m.M41, m.M42, m.M43);
        }
    }

    private bool _draggingTransform;
    private (Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale) _dragStartTransform;

    public void BeginTransformDrag()
    {
        if (_draggingTransform) return;
        _draggingTransform = true;
        _dragStartTransform = CaptureTransform();
    }

    public void UpdateTransformDrag(Vector3D<float> position, Quaternion<float> rotation, Vector3D<float> scale)
    {
        var t = _sceneObject.Transform;
        t.Position = position;
        t.Rotation = rotation;
        t.Scale = scale;
        NotifyTransformChanged();
    }

    public void EndTransformDrag()
    {
        if (!_draggingTransform) return;
        _draggingTransform = false;
        var current = CaptureTransform();
        var start = _dragStartTransform;
        bool changed = start.position != current.position || start.rotation != current.rotation || start.scale != current.scale;
        if (changed && UndoRedoManager.Instance.RecordingEnabled)
        {
            UndoRedoManager.Instance.Record(new TransformChangeCommand(
                _sceneObject,
                start.position, current.position,
                start.rotation, current.rotation,
                start.scale, current.scale));
        }
    }

    public void CancelTransformDrag()
    {
        if (!_draggingTransform) return;
        _draggingTransform = false;
        var start = _dragStartTransform;
        UpdateTransformDrag(start.position, start.rotation, start.scale);
    }

    // ---------- Inspector commands ----------

    [RelayCommand]
    public void ResetPosition()
    {
        var old = CaptureTransform();
        _sceneObject.Transform.Position = Vector3D<float>.Zero;
        NotifyTransformChanged();
        RecordTransform(old);
    }

    [RelayCommand]
    public void ResetRotation()
    {
        var old = CaptureTransform();
        _sceneObject.Transform.Rotation = Quaternion<float>.Identity;
        NotifyTransformChanged();
        OnPropertyChanged(nameof(RotationX));
        OnPropertyChanged(nameof(RotationY));
        OnPropertyChanged(nameof(RotationZ));
        RecordTransform(old);
    }

    [RelayCommand]
    public void ResetScale()
    {
        var old = CaptureTransform();
        _sceneObject.Transform.Scale = Vector3D<float>.One;
        NotifyTransformChanged();
        RecordTransform(old);
    }

    private void ApplyMaterial(float r, float g, float b, float metallic, float roughness, Action? after = null)
    {
        if (_sceneObject.Material == null) return;
        var old = CaptureMaterial();
        var m = _sceneObject.Material;
        m.Albedo = new Vector4D<float>(r, g, b, 1f);
        m.Metallic = metallic;
        m.Roughness = roughness;
        OnPropertyChanged(nameof(Metallic));
        OnPropertyChanged(nameof(Roughness));
        OnPropertyChanged(nameof(AlbedoR));
        OnPropertyChanged(nameof(AlbedoG));
        OnPropertyChanged(nameof(AlbedoB));
        RecordMaterial(old);
        after?.Invoke();
    }

    [RelayCommand]
    public void ApplyMaterialPreset(string? preset)
    {
        switch (preset)
        {
            case "Steel": ApplyMaterial(0.58f, 0.61f, 0.64f, 0.85f, 0.28f); break;
            case "Aluminum": ApplyMaterial(0.78f, 0.80f, 0.83f, 0.75f, 0.25f); break;
            case "Brass": ApplyMaterial(0.84f, 0.65f, 0.26f, 0.80f, 0.25f); break;
            case "Rubber": ApplyMaterial(0.10f, 0.10f, 0.11f, 0.0f, 0.85f); break;
            case "Plastic": ApplyMaterial(0.25f, 0.55f, 0.86f, 0.05f, 0.40f); break;
            case "Wood": ApplyMaterial(0.66f, 0.50f, 0.31f, 0.0f, 0.85f); break;
        }
    }

    [RelayCommand]
    public void ClearAlbedoMap()
    {
        if (_sceneObject.Material == null) return;
        _sceneObject.Material.AlbedoMapPath = null;
        OnPropertyChanged(nameof(AlbedoMapPath));
        OnPropertyChanged(nameof(HasAlbedoMap));
    }

    [RelayCommand]
    public void ClearNormalMap()
    {
        if (_sceneObject.Material == null) return;
        _sceneObject.Material.NormalMapPath = null;
        OnPropertyChanged(nameof(NormalMapPath));
        OnPropertyChanged(nameof(HasNormalMap));
    }
    public static SceneObjectViewModel CreateCube(string name = "Cube")
    {
        MeshFactory.GetCube(out Vertex[] vertices, out uint[] indices);
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = new MeshData(vertices, indices),
            Material = new Material
            {
                Albedo = new Vector4D<float>(1.0f, 0.5f, 0.2f, 1.0f),
                Metallic = 0.1f,
                Roughness = 0.5f
            }
        };
        return new SceneObjectViewModel(obj);
    }

    public static SceneObjectViewModel CreateSphere(string name = "Sphere")
    {
        MeshFactory.GetSphere(out Vertex[] vertices, out uint[] indices, 0.5f, 16, 16);
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = new MeshData(vertices, indices),
            Material = new Material
            {
                Albedo = new Vector4D<float>(0.2f, 0.6f, 1.0f, 1.0f),
                Metallic = 0.3f,
                Roughness = 0.4f
            }
        };
        return new SceneObjectViewModel(obj);
    }

    public static SceneObjectViewModel CreateCylinder(string name = "Cylinder")
    {
        MeshFactory.GetCylinder(out Vertex[] vertices, out uint[] indices);
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = new MeshData(vertices, indices),
            Material = new Material
            {
                Albedo = new Vector4D<float>(0.3f, 0.8f, 0.3f, 1.0f),
                Metallic = 0.2f,
                Roughness = 0.6f
            }
        };
        return new SceneObjectViewModel(obj);
    }

    public static SceneObjectViewModel CreateCone(string name = "Cone")
    {
        MeshFactory.GetCone(out Vertex[] vertices, out uint[] indices);
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = new MeshData(vertices, indices),
            Material = new Material
            {
                Albedo = new Vector4D<float>(0.9f, 0.7f, 0.1f, 1.0f),
                Metallic = 0.4f,
                Roughness = 0.3f
            }
        };
        return new SceneObjectViewModel(obj);
    }

    public static SceneObjectViewModel CreateTorus(string name = "Torus")
    {
        MeshFactory.GetTorus(out Vertex[] vertices, out uint[] indices);
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = new MeshData(vertices, indices),
            Material = new Material
            {
                Albedo = new Vector4D<float>(0.8f, 0.2f, 0.6f, 1.0f),
                Metallic = 0.6f,
                Roughness = 0.2f
            }
        };
        return new SceneObjectViewModel(obj);
    }

}
