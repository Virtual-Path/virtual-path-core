using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Outcome of a <see cref="ScenarioSceneGenerator"/> sync.</summary>
public sealed class ScenarioSceneSyncResult
{
    /// <summary>The plant layout the scene was synced from (mapped via <see cref="ScenarioV1Mapper.ToPlantLayout"/> for <c>Sync</c>).</summary>
    public PlantLayout? Plant { get; init; }

    /// <summary>Scenario import issues when the sync started from a Scenario v1 document (<c>Sync</c>); null for <c>SyncFromPlant</c>.</summary>
    public ScenarioImportResult? Import { get; init; }

    public IReadOnlyList<ValidationIssue> Issues => Import?.Issues ?? (IReadOnlyList<ValidationIssue>)Array.Empty<ValidationIssue>();
    public bool IsValid => Import == null || Import.IsValid;

    /// <summary>Station ids of the generated objects after the sync, in plant declaration order.</summary>
    public IReadOnlyList<string> StationIds { get; init; } = Array.Empty<string>();

    public int StationCount => StationIds.Count;

    /// <summary>Generated station roots created by this sync.</summary>
    public int Added { get; init; }

    /// <summary>Existing generated station roots whose name / children / transform / material were updated in place.</summary>
    public int Updated { get; init; }

    /// <summary>Existing generated station roots that were already up to date.</summary>
    public int Unchanged { get; init; }

    /// <summary>Generated station roots removed because their station no longer exists.</summary>
    public int Removed { get; init; }
}

/// <summary>
/// Turns a Scenario v1 document (or an existing <see cref="PlantLayout"/>) into lightweight per-station 3D scene
/// objects and keeps them in sync:
/// <list type="bullet">
/// <item>one generated assembly root per station (tagged <see cref="GeneratedMarker"/> and <see cref="StationIdMarker"/>)
///   at the station position (millimetres → scene metres, the <see cref="PlantSceneBuilder"/> convention) with the
///   station rotation <c>rotY</c>, sized and coloured from the same <see cref="PlantSceneBuilder.BuildSpecs"/> specs
///   (station body box + optional clearance pad);</item>
/// <item>re-running the sync is idempotent: existing station roots and their boxes are updated in place (matched by
///   station id), new stations are added, removed stations lose their generated objects, and user-created scene
///   objects are never touched;</item>
/// <item>every generated object carries <see cref="GeneratedMarker"/>, so project saves can filter generated visuals
///   out just like <see cref="PlantSceneBuilder.PlantVisualMarker"/> roots.</item>
/// </list>
/// The generator has no Avalonia UI dependency and works on a headless <see cref="SceneService"/>.
/// </summary>
public static class ScenarioSceneGenerator
{
    /// <summary>Custom property marking generated scenario / playback station objects (roots and children).</summary>
    public const string GeneratedMarker = "ScenarioGenerated";

    /// <summary>Custom property holding the Scenario / Plant station id on generated roots and their boxes.</summary>
    public const string StationIdMarker = "ScenarioStationId";

    /// <summary>Custom property holding the generated box kind (<see cref="StationBodyKind"/> or <see cref="ClearancePadKind"/>).</summary>
    public const string SpecKindMarker = "ScenarioSpecKind";

    public const string StationBodyKind = "StationBody";
    public const string ClearancePadKind = "ClearancePad";

    public static bool IsGeneratedObject(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(GeneratedMarker) != null;

    public static bool IsGeneratedObjectOrDescendant(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (IsGeneratedObject(current)) return true;
        }
        return false;
    }

    /// <summary>True when the scene currently holds at least one generated scenario station root.</summary>
    public static bool HasGeneratedObjects(SceneService scene)
        => scene != null && scene.SceneObjects.Any(IsGeneratedObject);

    /// <summary>Station id of a generated object (own marker or inherited from a generated ancestor); null otherwise.</summary>
    public static string? GetStationId(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            var id = current.SceneObject.GetCustomProperty<string>(StationIdMarker);
            if (!string.IsNullOrEmpty(id)) return id;
        }
        return null;
    }

    /// <summary>Generated box kind of the object itself (<see cref="StationBodyKind"/> / <see cref="ClearancePadKind"/>), or null.</summary>
    public static string? GetSpecKind(SceneObjectViewModel? vm)
        => vm?.SceneObject.GetCustomProperty<string>(SpecKindMarker);

    /// <summary>Find the generated station body box of a station in the scene (or null).</summary>
    public static SceneObjectViewModel? FindStationBody(SceneService scene, string stationId)
    {
        if (scene == null || string.IsNullOrEmpty(stationId)) return null;
        foreach (var root in scene.SceneObjects)
        {
            if (!IsGeneratedObject(root)) continue;
            if (!string.Equals(root.SceneObject.GetCustomProperty<string>(StationIdMarker), stationId, StringComparison.Ordinal)) continue;
            foreach (var child in root.Children)
            {
                if (string.Equals(GetSpecKind(child), StationBodyKind, StringComparison.Ordinal)) return child;
            }
        }
        return null;
    }

    /// <summary>
    /// Walk up from <paramref name="vm"/> to the generated station body object that contains it (nested equipment
    /// model containers / parts resolve to their station body), or null when the object is not inside a generated body.
    /// </summary>
    public static SceneObjectViewModel? FindStationBodyFor(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (IsGeneratedObject(current) && string.Equals(GetSpecKind(current), StationBodyKind, StringComparison.Ordinal))
                return current;
        }
        return null;
    }

    /// <summary>True when <paramref name="vm"/> is a nested equipment-model part (or container) of a generated station.</summary>
    public static bool IsEquipmentModelDescendant(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (PlantEquipmentVisuals.IsModelContainer(current) || PlantEquipmentVisuals.IsModelPart(current))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Map <paramref name="scenario"/> with <see cref="ScenarioV1Mapper.ToPlantLayout"/> and sync the generated
    /// station objects with the resulting plant. The result carries both the mapped plant (to load into the plant
    /// explorer) and the scenario import issues.
    /// </summary>
    public static ScenarioSceneSyncResult Sync(SceneService scene, ScenarioV1 scenario, EquipmentLibrary? library = null,
        PlantVisualOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(scenario);
        var import = ScenarioV1Mapper.ToPlantLayout(scenario, library);
        var synced = SyncCore(scene, import.Plant, library, options);
        return new ScenarioSceneSyncResult
        {
            Plant = import.Plant,
            Import = import,
            StationIds = synced.StationIds,
            Added = synced.Added,
            Updated = synced.Updated,
            Unchanged = synced.Unchanged,
            Removed = synced.Removed
        };
    }

    /// <summary>
    /// Sync the generated station objects with an existing plant. Pass a null/station-less plant to remove every
    /// generated station object. Returns the station ids present after the sync and the add/update/remove counts.
    /// </summary>
    public static ScenarioSceneSyncResult SyncFromPlant(SceneService scene, PlantLayout? plant, EquipmentLibrary? library = null,
        PlantVisualOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        return SyncCore(scene, plant, library, options);
    }

    private sealed class BuildContext
    {
        public BuildContext(EquipmentLibrary? library, PlantModelMeshResolver resolver, EquipmentDetailLevel detail)
        {
            Library = library;
            Resolver = resolver;
            Detail = detail;
        }

        public EquipmentLibrary? Library { get; }
        public PlantModelMeshResolver Resolver { get; }
        public EquipmentDetailLevel Detail { get; }
    }

    private static ScenarioSceneSyncResult SyncCore(SceneService scene, PlantLayout? plant, EquipmentLibrary? library, PlantVisualOptions? options)
    {
        options ??= PlantVisualOptions.Default;
        // Group the PlantSceneBuilder specs (pad + body) per station, keeping declaration order.
        var specs = PlantSceneBuilder.BuildSpecs(plant, library);
        int stationCount = 0;
        foreach (var spec in specs)
            if (spec.Kind == PlantSceneSpecKind.StationBody) stationCount++;
        var detail = options.DetailOverride ?? PlantLodPolicy.DecideDetailLevel(stationCount, options.Lod);
        var context = new BuildContext(library, options.Resolver, detail);

        var groups = new List<StationSpecGroup>();
        var groupById = new Dictionary<string, StationSpecGroup>(StringComparer.Ordinal);
        foreach (var rawSpec in specs)
        {
            var spec = rawSpec.Detail == detail ? rawSpec : rawSpec with { Detail = detail };
            if (!groupById.TryGetValue(spec.StationId, out var group))
            {
                group = new StationSpecGroup(spec.StationId);
                groupById[spec.StationId] = group;
                groups.Add(group);
            }
            group.Specs.Add(spec);
        }

        // Existing generated station roots, keyed by station id. Duplicates (should not happen) are removed.
        var existing = new Dictionary<string, SceneObjectViewModel>(StringComparer.Ordinal);
        var staleExtras = new List<SceneObjectViewModel>();
        foreach (var root in scene.SceneObjects)
        {
            if (!IsGeneratedObject(root)) continue;
            string? stationId = root.SceneObject.GetCustomProperty<string>(StationIdMarker);
            if (string.IsNullOrEmpty(stationId) || existing.ContainsKey(stationId!) || !groupById.ContainsKey(stationId!))
            {
                staleExtras.Add(root);
                continue;
            }
            existing[stationId!] = root;
        }

        int added = 0, updated = 0, unchanged = 0;
        var stationIds = new List<string>(groups.Count);
        foreach (var group in groups)
        {
            stationIds.Add(group.StationId);
            if (existing.TryGetValue(group.StationId, out var root))
            {
                if (UpdateStationRoot(root, group, context)) updated++;
                else unchanged++;
            }
            else
            {
                var created = CreateStationRoot(group, context);
                scene.AddExisting(created);
                added++;
            }
        }

        int removed = 0;
        foreach (var root in staleExtras)
        {
            scene.RemoveObject(root);
            removed++;
        }
        foreach (var pair in existing)
        {
            if (groupById.ContainsKey(pair.Key)) continue;
            scene.RemoveObject(pair.Value);
            removed++;
        }

        return new ScenarioSceneSyncResult
        {
            Plant = plant,
            StationIds = stationIds,
            Added = added,
            Updated = updated,
            Unchanged = unchanged,
            Removed = removed
        };
    }

    private sealed class StationSpecGroup
    {
        public StationSpecGroup(string stationId) { StationId = stationId; }
        public string StationId { get; }
        public List<PlantSceneObjectSpec> Specs { get; } = new();
        public PlantSceneObjectSpec? Body => Specs.FirstOrDefault(s => s.Kind == PlantSceneSpecKind.StationBody);
        public PlantSceneObjectSpec? Pad => Specs.FirstOrDefault(s => s.Kind == PlantSceneSpecKind.ClearancePad);
    }

    private static SceneObjectViewModel CreateStationRoot(StationSpecGroup group, BuildContext context)
    {
        var rootObject = new SceneObject { Name = group.Body?.Name ?? group.StationId };
        TagObject(rootObject, group.StationId, specKind: null);
        var root = new SceneObjectViewModel(rootObject);
        foreach (var spec in group.Specs)
            root.AddChildViewModel(CreateChild(spec, context));
        return root;
    }

    private static SceneObjectViewModel CreateChild(PlantSceneObjectSpec spec, BuildContext context)
    {
        var primitive = BuildPrimitive(spec);
        var child = SceneObjectViewModel.CreateParametric(spec.Name, primitive);
        var sceneObject = child.SceneObject;
        ApplyMaterial(sceneObject, spec);
        ApplyTransform(sceneObject, spec);
        TagObject(sceneObject, spec.StationId, KindOf(spec));
        if (spec.Kind == PlantSceneSpecKind.StationBody)
            ApplyEquipmentModel(child, spec, context);
        return child;
    }

    private static bool UpdateStationRoot(SceneObjectViewModel root, StationSpecGroup group, BuildContext context)
    {
        bool changed = false;
        var rootObject = root.SceneObject;
        string desiredName = group.Body?.Name ?? group.StationId;
        if (!string.Equals(rootObject.Name, desiredName, StringComparison.Ordinal))
        {
            rootObject.Name = desiredName;
            root.Name = desiredName;
            changed = true;
        }
        changed |= EnsureTag(rootObject, group.StationId, specKind: null);

        // Desired children by kind (at most one body and one clearance pad).
        var desired = new Dictionary<string, PlantSceneObjectSpec>(StringComparer.Ordinal);
        foreach (var spec in group.Specs)
            desired[KindOf(spec)] = spec;

        // Remove generated children that are no longer wanted.
        foreach (var child in root.Children.ToList())
        {
            string? kind = GetSpecKind(child);
            if (kind == null || !desired.ContainsKey(kind))
            {
                root.RemoveChildViewModel(child);
                changed = true;
            }
        }

        foreach (var spec in group.Specs)
        {
            string kind = KindOf(spec);
            var child = root.Children.FirstOrDefault(c => string.Equals(GetSpecKind(c), kind, StringComparison.Ordinal));
            if (child == null)
            {
                root.AddChildViewModel(CreateChild(spec, context));
                changed = true;
                continue;
            }
            changed |= UpdateChild(child, spec, context);
        }
        return changed;
    }

    private static bool UpdateChild(SceneObjectViewModel child, PlantSceneObjectSpec spec, BuildContext context)
    {
        bool changed = false;
        var sceneObject = child.SceneObject;
        if (!string.Equals(sceneObject.Name, spec.Name, StringComparison.Ordinal))
        {
            sceneObject.Name = spec.Name;
            changed = true;
        }

        var nextPrimitive = BuildPrimitive(spec);
        var current = sceneObject.GetCustomProperty<ParametricPrimitive>("Parametric");
        if (current == null || !SamePrimitive(current, nextPrimitive))
        {
            sceneObject.SetCustomProperty("Parametric", nextPrimitive);
            sceneObject.MeshBlueprint = nextPrimitive.BuildMesh();
            sceneObject.Mesh = null;
            changed = true;
        }

        var transform = sceneObject.Transform;
        var rotation = RotationFor(spec);
        if (transform.Position != spec.Position || transform.Rotation != rotation)
        {
            transform.Position = spec.Position;
            transform.Rotation = rotation;
            changed = true;
        }

        changed |= ApplyMaterial(sceneObject, spec);
        changed |= EnsureTag(sceneObject, spec.StationId, KindOf(spec));
        if (spec.Kind == PlantSceneSpecKind.StationBody)
            changed |= ApplyEquipmentModel(child, spec, context);
        if (changed) child.Refresh();
        return changed;
    }

    /// <summary>
    /// Resolve the station's equipment model descriptor and attach / refresh the nested model container under the
    /// body object. Container and parts are tagged as generated with the station id so saves filter them and
    /// picking / playback resolve them back to the station.
    /// </summary>
    private static bool ApplyEquipmentModel(SceneObjectViewModel body, PlantSceneObjectSpec spec, BuildContext context)
    {
        var descriptor = context.Resolver.Resolve(spec.ModelId, context.Library, context.Detail);
        return PlantEquipmentVisuals.Apply(body, spec, descriptor, obj =>
        {
            obj.SetCustomProperty(GeneratedMarker, "1");
            obj.SetCustomProperty(StationIdMarker, spec.StationId);
        });
    }

    private static string KindOf(PlantSceneObjectSpec spec)
        => spec.Kind == PlantSceneSpecKind.ClearancePad ? ClearancePadKind : StationBodyKind;

    private static ParametricPrimitive BuildPrimitive(PlantSceneObjectSpec spec)
    {
        float minDimension = MathF.Min(spec.Size.X, MathF.Min(spec.Size.Y, spec.Size.Z));
        float bevel = spec.Kind == PlantSceneSpecKind.ClearancePad
            ? MathF.Min(0.004f, minDimension * 0.1f)
            : MathF.Min(0.02f, minDimension * 0.08f);
        return ParametricPrimitive.CreateBox(spec.Size.X, spec.Size.Y, spec.Size.Z, bevel);
    }

    private static Quaternion<float> RotationFor(PlantSceneObjectSpec spec)
        => Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, spec.RotationYDegrees * (MathF.PI / 180f));

    private static void ApplyTransform(SceneObject sceneObject, PlantSceneObjectSpec spec)
    {
        sceneObject.Transform.Position = spec.Position;
        sceneObject.Transform.Rotation = RotationFor(spec);
    }

    private static bool ApplyMaterial(SceneObject sceneObject, PlantSceneObjectSpec spec)
    {
        if (sceneObject.Material == null)
        {
            sceneObject.Material = new Material();
        }
        var material = sceneObject.Material;
        string name = spec.IsPlaceholder ? "PlantPlaceholder" : "PlantEquipment";
        float metallic = spec.Kind == PlantSceneSpecKind.ClearancePad ? 0f : 0.2f;
        const float roughness = 0.65f;
        bool changed = false;
        if (!string.Equals(material.Name, name, StringComparison.Ordinal)) { material.Name = name; changed = true; }
        if (material.Albedo != spec.Color) { material.Albedo = spec.Color; changed = true; }
        if (material.Metallic != metallic) { material.Metallic = metallic; changed = true; }
        if (material.Roughness != roughness) { material.Roughness = roughness; changed = true; }
        return changed;
    }

    private static void TagObject(SceneObject sceneObject, string stationId, string? specKind)
    {
        sceneObject.SetCustomProperty(GeneratedMarker, "1");
        sceneObject.SetCustomProperty(StationIdMarker, stationId);
        if (specKind != null)
            sceneObject.SetCustomProperty(SpecKindMarker, specKind);
    }

    private static bool EnsureTag(SceneObject sceneObject, string stationId, string? specKind)
    {
        bool changed = false;
        if (sceneObject.GetCustomProperty<string>(GeneratedMarker) != "1") { sceneObject.SetCustomProperty(GeneratedMarker, "1"); changed = true; }
        if (sceneObject.GetCustomProperty<string>(StationIdMarker) != stationId) { sceneObject.SetCustomProperty(StationIdMarker, stationId); changed = true; }
        if (specKind != null && sceneObject.GetCustomProperty<string>(SpecKindMarker) != specKind)
        {
            sceneObject.SetCustomProperty(SpecKindMarker, specKind);
            changed = true;
        }
        return changed;
    }

    private static bool SamePrimitive(ParametricPrimitive a, ParametricPrimitive b)
        => a.Kind == b.Kind && a.SizeX == b.SizeX && a.SizeY == b.SizeY && a.SizeZ == b.SizeZ
           && a.Bevel == b.Bevel && a.Radius == b.Radius && a.InnerRadius == b.InnerRadius
           && a.Height == b.Height && a.Sides == b.Sides;
}
