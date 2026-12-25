using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Which placeholder shape a <see cref="PlantSceneObjectSpec"/> describes.</summary>
public enum PlantSceneSpecKind
{
    /// <summary>Opaque box representing the station envelope (footprint × model height).</summary>
    StationBody,

    /// <summary>Flat pad around the station footprint visualising the required clearance.</summary>
    ClearancePad
}

/// <summary>
/// Pure description of one scene object generated from a plant station. Positions and sizes are in
/// scene metres (the editor's 3D convention); plant data stays in millimetres, so values are divided by 1000.
/// </summary>
public sealed record PlantSceneObjectSpec(
    string Name,
    PlantSceneSpecKind Kind,
    string ZoneId,
    string LineId,
    string StationId,
    string ModelId,
    Vector3D<float> Position,
    Vector3D<float> Size,
    float RotationYDegrees,
    Vector4D<float> Color,
    bool IsPlaceholder)
{
    /// <summary>Equipment category (e.g. <c>conveyor</c>, <c>inspection</c>, <c>machining</c>); empty for unknown models.</summary>
    public string Category { get; init; } = "";

    /// <summary>True when the model exists in the equipment library and resolves to a real builtin source.</summary>
    public bool IsResolved { get; init; }

    /// <summary>True when the model id is not present in the equipment library at all.</summary>
    public bool IsUnknown { get; init; }

    /// <summary>Equipment detail level used when visuals are built from this spec list (set by the builders).</summary>
    public EquipmentDetailLevel Detail { get; init; } = EquipmentDetailLevel.Detailed;
}

/// <summary>
/// Converts a <see cref="PlantLayout"/> into scene objects for the 3D viewport: one station body per station
/// (parametrised on the station footprint + equipment model height) plus a thin clearance pad when the station
/// requires clearance. In the scene graph the body object additionally carries a nested equipment model
/// (<see cref="PlantEquipmentVisuals"/>): real procedural geometry resolved by <see cref="PlantModelMeshResolver"/>
/// for builtin sources, an improved placeholder shell for documented placeholders, or the plain envelope box for
/// unknown models. The spec list itself stays pure data and is also used by the playback layout and spatial index.
/// </summary>
public static class PlantSceneBuilder
{
    /// <summary>Custom property key marking generated plant-visualisation scene roots (excluded from project saves).</summary>
    public const string PlantVisualMarker = "PlantVisual";

    /// <summary>Fallback station height in millimetres when the equipment model is unknown or has no height.</summary>
    public const float DefaultHeightMm = 1800f;

    /// <summary>Thickness of the clearance pad in millimetres (starts at the station base elevation).</summary>
    public const float ClearancePadThicknessMm = 20f;

    private const float MmToMetres = 0.001f;

    /// <summary>Amber: the model resolves to a placeholder source (no dedicated mesh yet).</summary>
    public static readonly Vector4D<float> PlaceholderColor = new(0.86f, 0.53f, 0.20f, 1f);

    /// <summary>Steel blue: the model resolves to a real builtin part / procedural scene stand-in.</summary>
    public static readonly Vector4D<float> ResolvedColor = new(0.36f, 0.52f, 0.70f, 1f);

    /// <summary>Red: the model id is not present in the equipment library at all.</summary>
    public static readonly Vector4D<float> UnknownColor = new(0.80f, 0.28f, 0.26f, 1f);

    /// <summary>Dark teal: clearance pad around a station footprint.</summary>
    public static readonly Vector4D<float> ClearancePadColor = new(0.22f, 0.38f, 0.36f, 1f);

    /// <summary>
    /// True when the equipment source is a documented placeholder: registered in
    /// <see cref="BuiltinEquipmentSources"/> as a placeholder or simply starting with <c>builtin:placeholder/</c>.
    /// </summary>
    public static bool IsPlaceholderSource(string? source)
        => BuiltinEquipmentSources.IsPlaceholder(source)
           || (source != null && source.StartsWith(BuiltinEquipmentSources.PlaceholderPrefix, StringComparison.Ordinal));

    public static bool IsPlantVisualObject(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(PlantVisualMarker) != null;

    public static bool IsPlantVisualObjectOrDescendant(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (IsPlantVisualObject(current))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Build the placeholder spec list for every station in <paramref name="plant"/> (zones → lines → stations,
    /// in declaration order). Pads come directly before their station body. Returns an empty list for a null or
    /// station-less plant.
    /// </summary>
    public static IReadOnlyList<PlantSceneObjectSpec> BuildSpecs(PlantLayout? plant, EquipmentLibrary? library = null)
    {
        var specs = new List<PlantSceneObjectSpec>();
        if (plant?.Zones == null)
            return specs;

        foreach (var zone in plant.Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (var line in zone.Lines)
            {
                if (line?.Stations == null) continue;
                foreach (var station in line.Stations)
                {
                    if (station == null) continue;
                    AddStationSpecs(specs, zone.Id, line.Id, station, library);
                }
            }
        }
        return specs;
    }

    /// <summary>
    /// Build an assembly root tagged with <see cref="PlantVisualMarker"/> whose children are the station specs
    /// (clearance pads + station bodies). Each body child carries a nested equipment model built from the
    /// resolved model descriptor. Returns null when the plant has no stations (nothing to visualise).
    /// </summary>
    public static SceneObjectViewModel? BuildSceneObject(PlantLayout? plant, EquipmentLibrary? library = null, string? rootName = null,
        PlantVisualOptions? options = null)
    {
        if (plant == null)
            return null;
        var specs = BuildSpecs(plant, library);
        if (specs.Count == 0)
            return null;

        options ??= PlantVisualOptions.Default;
        int stationCount = 0;
        foreach (var spec in specs)
            if (spec.Kind == PlantSceneSpecKind.StationBody) stationCount++;
        var detail = options.DetailOverride ?? PlantLodPolicy.DecideDetailLevel(stationCount, options.Lod);

        var rootObject = new SceneObject
        {
            Name = rootName ?? LocalizationText.Format("PlantVisualRootName", "{0} · Layout", plant.Name)
        };
        rootObject.SetCustomProperty(PlantVisualMarker, PlantVisualMarker);
        var root = new SceneObjectViewModel(rootObject);

        foreach (var spec in specs)
        {
            float minDimension = MathF.Min(spec.Size.X, MathF.Min(spec.Size.Y, spec.Size.Z));
            float bevel = spec.Kind == PlantSceneSpecKind.ClearancePad
                ? MathF.Min(0.004f, minDimension * 0.1f)
                : MathF.Min(0.02f, minDimension * 0.08f);
            var primitive = ParametricPrimitive.CreateBox(spec.Size.X, spec.Size.Y, spec.Size.Z, bevel);
            var child = SceneObjectViewModel.CreateParametric(spec.Name, primitive);
            var sceneObject = child.SceneObject;
            if (sceneObject.Material != null)
            {
                sceneObject.Material.Name = spec.IsPlaceholder ? "PlantPlaceholder" : "PlantEquipment";
                sceneObject.Material.Albedo = spec.Color;
                sceneObject.Material.Metallic = spec.Kind == PlantSceneSpecKind.ClearancePad ? 0f : 0.2f;
                sceneObject.Material.Roughness = 0.65f;
            }
            sceneObject.Transform.Position = spec.Position;
            sceneObject.Transform.Rotation = Quaternion<float>.CreateFromAxisAngle(
                Vector3D<float>.UnitY, spec.RotationYDegrees * (MathF.PI / 180f));

            if (spec.Kind == PlantSceneSpecKind.StationBody)
            {
                var descriptor = options.Resolver.Resolve(spec.ModelId, library, detail);
                PlantEquipmentVisuals.Apply(child, spec, descriptor);
            }
            root.AddChildViewModel(child);
        }
        return root;
    }

    private static void AddStationSpecs(List<PlantSceneObjectSpec> specs, string zoneId, string lineId, PlantStation station, EquipmentLibrary? library)
    {
        var model = library?.Find(station.ModelId);
        var transform = station.Transform ?? new StationTransform();
        float scale = float.IsFinite(transform.Scale) && transform.Scale > 0f ? transform.Scale : 1f;

        float footprintWidth = station.Footprint?.Width ?? 0f;
        float footprintDepth = station.Footprint?.Depth ?? 0f;
        float modelHeight = model?.Footprint?.Height ?? 0f;
        float widthMm = (footprintWidth > 0f ? footprintWidth : FallbackWidth(model)) * scale;
        float depthMm = (footprintDepth > 0f ? footprintDepth : FallbackDepth(model)) * scale;
        float heightMm = (modelHeight > 0f ? modelHeight : DefaultHeightMm) * scale;
        float clearanceMm = MathF.Max(0f, station.Footprint?.Clearance ?? 0f) * scale;

        bool isUnknown = model == null;
        bool isPlaceholder = isUnknown || IsPlaceholderSource(model!.Source);
        bool isResolved = !isUnknown && !isPlaceholder;
        string category = model?.Category ?? "";
        var color = model == null ? UnknownColor : isPlaceholder ? PlaceholderColor : ResolvedColor;
        var pos = transform.Pos;
        string stationLabel = string.IsNullOrWhiteSpace(station.Name) ? station.Id : $"{station.Name} [{station.Id}]";

        if (clearanceMm > 0f)
        {
            specs.Add(new PlantSceneObjectSpec(
                Name: LocalizationText.Format("PlantSceneClearanceName", "Clearance {0}", station.Id),
                Kind: PlantSceneSpecKind.ClearancePad,
                ZoneId: zoneId,
                LineId: lineId,
                StationId: station.Id,
                ModelId: station.ModelId,
                Position: new Vector3D<float>(
                    pos.X * MmToMetres,
                    (pos.Y + ClearancePadThicknessMm * 0.5f) * MmToMetres,
                    pos.Z * MmToMetres),
                Size: new Vector3D<float>(
                    (widthMm + clearanceMm * 2f) * MmToMetres,
                    ClearancePadThicknessMm * MmToMetres,
                    (depthMm + clearanceMm * 2f) * MmToMetres),
                RotationYDegrees: transform.RotY,
                Color: ClearancePadColor,
                IsPlaceholder: isPlaceholder)
            {
                Category = category,
                IsResolved = isResolved,
                IsUnknown = isUnknown
            });
        }

        specs.Add(new PlantSceneObjectSpec(
            Name: stationLabel,
            Kind: PlantSceneSpecKind.StationBody,
            ZoneId: zoneId,
            LineId: lineId,
            StationId: station.Id,
            ModelId: station.ModelId,
            Position: new Vector3D<float>(
                pos.X * MmToMetres,
                (pos.Y + heightMm * 0.5f) * MmToMetres,
                pos.Z * MmToMetres),
            Size: new Vector3D<float>(widthMm * MmToMetres, heightMm * MmToMetres, depthMm * MmToMetres),
            RotationYDegrees: transform.RotY,
            Color: color,
            IsPlaceholder: isPlaceholder)
        {
            Category = category,
            IsResolved = isResolved,
            IsUnknown = isUnknown
        });
    }

    private static float FallbackWidth(EquipmentModelDefinition? model)
    {
        float width = model?.Footprint?.Width ?? 0f;
        return width > 0f ? width : StationFootprint.DefaultWidth;
    }

    private static float FallbackDepth(EquipmentModelDefinition? model)
    {
        float depth = model?.Footprint?.Depth ?? 0f;
        return depth > 0f ? depth : StationFootprint.DefaultDepth;
    }
}
