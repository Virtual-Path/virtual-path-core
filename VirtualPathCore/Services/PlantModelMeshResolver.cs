using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Options for building plant / scenario station visuals with real equipment meshes.</summary>
public sealed class PlantVisualOptions
{
    /// <summary>Resolver (and descriptor cache) used to turn model ids into mesh descriptors.</summary>
    public PlantModelMeshResolver Resolver { get; init; } = PlantModelMeshResolver.Shared;

    /// <summary>LOD thresholds; <see cref="PlantLodSettings.DetailedStationLimit"/> selects simplified silhouettes for big plants.</summary>
    public PlantLodSettings Lod { get; init; } = PlantLodSettings.Default;

    /// <summary>Force a detail level instead of deriving it from the station count (<see cref="PlantLodPolicy.DecideDetailLevel"/>).</summary>
    public EquipmentDetailLevel? DetailOverride { get; init; }

    public static PlantVisualOptions Default { get; } = new();
}

/// <summary>
/// Resolves an equipment <c>ModelId</c> to a cached <see cref="EquipmentMeshDescriptor"/> (real builtin geometry
/// when available, improved placeholder shell for documented placeholders, plain envelope box for unknown ids).
/// The cache is keyed by model id + version (+ source / category / detail) and never throws on unknown models;
/// failed builds fall back to the placeholder descriptor. UI-free and thread-safe.
/// </summary>
public sealed class PlantModelMeshResolver
{
    /// <summary>Process-wide shared resolver/cache used by the scene builders.</summary>
    public static PlantModelMeshResolver Shared { get; } = new();

    private readonly object _gate = new();
    private readonly Dictionary<string, EquipmentMeshDescriptor> _cache = new(StringComparer.Ordinal);
    private int _buildCount;

    /// <summary>Number of descriptors actually built (cache misses); useful for tests and diagnostics.</summary>
    public int BuildCount
    {
        get { lock (_gate) return _buildCount; }
    }

    /// <summary>Number of cached descriptors.</summary>
    public int CacheCount
    {
        get { lock (_gate) return _cache.Count; }
    }

    public IReadOnlyCollection<string> CacheKeys
    {
        get { lock (_gate) return _cache.Keys.ToList(); }
    }

    /// <summary>Drop every cached descriptor (e.g. after editing the equipment library).</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _cache.Clear();
            _buildCount = 0;
        }
    }

    /// <summary>Resolve by model id against an equipment library; unknown ids resolve to the unknown-box descriptor.</summary>
    public EquipmentMeshDescriptor Resolve(string? modelId, EquipmentLibrary? library, EquipmentDetailLevel detail = EquipmentDetailLevel.Detailed)
        => ResolveCore(modelId == null ? null : library?.Find(modelId), modelId, detail);

    /// <summary>Resolve a library model definition directly.</summary>
    public EquipmentMeshDescriptor Resolve(EquipmentModelDefinition? model, EquipmentDetailLevel detail = EquipmentDetailLevel.Detailed)
        => ResolveCore(model, model?.Id, detail);

    private EquipmentMeshDescriptor ResolveCore(EquipmentModelDefinition? model, string? requestedId, EquipmentDetailLevel detail)
    {
        string key = EquipmentMeshFactory.CacheKey(model, requestedId, detail);
        lock (_gate)
        {
            if (_cache.TryGetValue(key, out var cached))
                return cached;

            EquipmentMeshDescriptor descriptor;
            try
            {
                descriptor = EquipmentMeshFactory.Build(model, requestedId, detail, key);
            }
            catch (Exception)
            {
                // Never let a broken generator / manifest entry crash scene generation.
                descriptor = EquipmentMeshFactory.BuildFallback(model, requestedId, detail, key);
            }
            _cache[key] = descriptor;
            _buildCount++;
            return descriptor;
        }
    }
}

/// <summary>
/// Attaches the nested equipment-model visuals (a <c>EquipmentModel</c> container with shared-geometry parts)
/// under a station body object. The body object itself stays in place as the logical / selectable station node:
/// its legacy parametric box is deactivated when real parts replace it (or kept for unknown models). Geometry
/// (<see cref="MeshData"/>) is shared between every station that uses the same model; only the lightweight
/// <see cref="SceneObject"/> / <see cref="Material"/> wrappers and transforms are per station.
/// </summary>
public static class PlantEquipmentVisuals
{
    public const string ContainerMarker = "PlantEquipmentModel";
    public const string PartMarker = "PlantEquipmentPart";
    public const string ModelIdProperty = "PlantEquipmentModelId";
    public const string CacheKeyProperty = "PlantEquipmentCacheKey";
    public const string DetailProperty = "PlantEquipmentDetail";
    public const string PartNameProperty = "PlantEquipmentPartName";
    public const string ContainerName = "EquipmentModel";
    public const string ContainerSuffix = " · model";

    public static bool IsModelContainer(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(ContainerMarker) != null;

    public static bool IsModelPart(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(PartMarker) != null;

    /// <summary>The nested model container of a station body object, or null.</summary>
    public static SceneObjectViewModel? FindContainer(SceneObjectViewModel? bodyVm)
        => bodyVm?.Children.FirstOrDefault(IsModelContainer);

    /// <summary>All model part objects under a body (empty when the body shows the legacy box).</summary>
    public static IReadOnlyList<SceneObjectViewModel> FindParts(SceneObjectViewModel? bodyVm)
        => FindContainer(bodyVm)?.Children ?? (IReadOnlyList<SceneObjectViewModel>)Array.Empty<SceneObjectViewModel>();

    /// <summary>
    /// For an object inside a nested equipment model (container or part), the station body object that owns the
    /// container; null for the body itself or anything outside a model.
    /// </summary>
    public static SceneObjectViewModel? FindOwningBody(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (IsModelContainer(current))
                return current.Parent;
        }
        return null;
    }

    /// <summary>Scale that maps the descriptor envelope (model footprint in metres) onto the station body size.</summary>
    public static Vector3D<float> ScaleFor(PlantSceneObjectSpec spec, EquipmentMeshDescriptor descriptor)
    {
        var e = descriptor.Envelope;
        return new Vector3D<float>(
            e.X > 1e-5f ? spec.Size.X / e.X : 1f,
            e.Y > 1e-5f ? spec.Size.Y / e.Y : 1f,
            e.Z > 1e-5f ? spec.Size.Z / e.Z : 1f);
    }

    /// <summary>Local position of the model container relative to the body centre (body origin = envelope base centre).</summary>
    public static Vector3D<float> ContainerPosition(PlantSceneObjectSpec spec)
        => new(0f, -spec.Size.Y * 0.5f, 0f);

    /// <summary>Create a fresh model container (not yet parented) with one child per descriptor part.</summary>
    public static SceneObjectViewModel CreateContainer(PlantSceneObjectSpec spec, EquipmentMeshDescriptor descriptor)
    {
        var containerObject = new SceneObject
        {
            Name = ContainerName,
            MeshBlueprint = null,
            Material = null
        };
        containerObject.SetCustomProperty(ContainerMarker, "1");
        containerObject.SetCustomProperty(ModelIdProperty, descriptor.ModelId);
        containerObject.SetCustomProperty(CacheKeyProperty, descriptor.CacheKey);
        containerObject.SetCustomProperty(DetailProperty, descriptor.Detail.ToString());
        containerObject.Transform.Position = ContainerPosition(spec);
        containerObject.Transform.Scale = ScaleFor(spec, descriptor);

        var container = new SceneObjectViewModel(containerObject);
        foreach (var part in descriptor.Parts)
        {
            var partObject = new SceneObject
            {
                Name = part.Name,
                MeshBlueprint = part.Mesh, // shared CPU geometry (reference-equal across stations)
                Material = part.Material.CreateMaterial()
            };
            partObject.Transform.Position = part.LocalPosition;
            partObject.Transform.Rotation = part.LocalRotation;
            partObject.Transform.Scale = part.LocalScale;
            partObject.SetCustomProperty(PartMarker, "1");
            partObject.SetCustomProperty(ModelIdProperty, descriptor.ModelId);
            partObject.SetCustomProperty(PartNameProperty, part.Name);
            container.AddChildViewModel(new SceneObjectViewModel(partObject));
        }
        return container;
    }

    private static bool ContainerMatches(SceneObjectViewModel container, PlantSceneObjectSpec spec, EquipmentMeshDescriptor descriptor,
        Vector3D<float> desiredPosition, Vector3D<float> desiredScale)
    {
        var obj = container.SceneObject;
        if (!string.Equals(obj.GetCustomProperty<string>(CacheKeyProperty), descriptor.CacheKey, StringComparison.Ordinal)) return false;
        if (!string.Equals(obj.GetCustomProperty<string>(ModelIdProperty), descriptor.ModelId, StringComparison.Ordinal)) return false;
        if (!string.Equals(obj.GetCustomProperty<string>(DetailProperty), descriptor.Detail.ToString(), StringComparison.Ordinal)) return false;
        if (obj.Transform.Position != desiredPosition || obj.Transform.Scale != desiredScale) return false;
        if (container.Children.Count != descriptor.Parts.Count) return false;

        for (int i = 0; i < descriptor.Parts.Count; i++)
        {
            var part = descriptor.Parts[i];
            var child = container.Children[i];
            if (!ReferenceEquals(child.SceneObject.MeshBlueprint, part.Mesh)) return false;
            if (!string.Equals(child.SceneObject.GetCustomProperty<string>(PartNameProperty), part.Name, StringComparison.Ordinal)) return false;
            if (child.SceneObject.Transform.Position != part.LocalPosition) return false;
            if (child.SceneObject.Material == null) return false;
        }
        return true;
    }

    /// <summary>
    /// Create or refresh the nested equipment model under <paramref name="bodyVm"/> for <paramref name="spec"/>.
    /// Returns true when anything changed (container rebuilt, removed or body visibility toggled); repeated calls
    /// with the same descriptor / size are no-ops. <paramref name="configure"/> is invoked for the container and
    /// every part object before they are added (used by the scenario generator to tag generated objects).
    /// </summary>
    public static bool Apply(SceneObjectViewModel bodyVm, PlantSceneObjectSpec spec, EquipmentMeshDescriptor descriptor,
        Action<SceneObject>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bodyVm);
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentNullException.ThrowIfNull(descriptor);

        var bodyObject = bodyVm.SceneObject;
        var existing = FindContainer(bodyVm);
        if (descriptor.Parts.Count == 0)
        {
            bool changed = false;
            if (existing != null)
            {
                bodyVm.RemoveChildViewModel(existing);
                changed = true;
            }
            if (!bodyObject.Active)
            {
                bodyObject.Active = true;
                changed = true;
            }
            return changed;
        }

        bool hideEnvelopeBox = descriptor.HideEnvelopeBox;
        bool desiredActive = !hideEnvelopeBox;
        var desiredPosition = ContainerPosition(spec);
        var desiredScale = ScaleFor(spec, descriptor);

        if (existing != null && ContainerMatches(existing, spec, descriptor, desiredPosition, desiredScale))
        {
            if (bodyObject.Active != desiredActive)
            {
                bodyObject.Active = desiredActive;
                return true;
            }
            return false;
        }

        if (existing != null)
            bodyVm.RemoveChildViewModel(existing);

        var container = CreateContainer(spec, descriptor);
        configure?.Invoke(container.SceneObject);
        foreach (var child in container.Children)
            configure?.Invoke(child.SceneObject);
        bodyVm.AddChildViewModel(container);

        if (bodyObject.Active != desiredActive)
            bodyObject.Active = desiredActive;
        return true;
    }
}
