using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>How an equipment model's visual geometry was resolved.</summary>
public enum EquipmentMeshKind
{
    /// <summary>A real procedural mesh derived from a <c>builtin:part/...</c>, <c>builtin:scene/...</c> or <c>builtin:equip/...</c> source.</summary>
    Resolved,

    /// <summary>A documented placeholder (no dedicated generator yet): improved placeholder shell around the envelope.</summary>
    Placeholder,

    /// <summary>The model id is not in the equipment library at all: plain envelope box in the unknown colour.</summary>
    Unknown
}

/// <summary>Value-type snapshot of a PBR material so descriptors can be shared between stations.</summary>
public readonly record struct EquipmentMaterialSpec(
    string Name,
    Vector4D<float> Albedo,
    float Metallic,
    float Roughness,
    SurfaceDetail Detail = SurfaceDetail.None,
    float DetailScale = 1f,
    Vector3D<float> Emissive = default,
    float EmissiveIntensity = 0f)
{
    /// <summary>Create an independent <see cref="Material"/> instance for one scene object.</summary>
    public Material CreateMaterial() => new()
    {
        Name = Name,
        Albedo = Albedo,
        Metallic = Metallic,
        Roughness = Roughness,
        Detail = Detail,
        DetailScale = DetailScale,
        Emissive = Emissive,
        EmissiveIntensity = EmissiveIntensity
    };

    public static EquipmentMaterialSpec FromMaterial(Material? material, string fallbackName)
    {
        if (material == null)
            return new EquipmentMaterialSpec(fallbackName, new Vector4D<float>(0.74f, 0.76f, 0.79f, 1f), 0.2f, 0.55f);
        return new EquipmentMaterialSpec(
            string.IsNullOrWhiteSpace(material.Name) ? fallbackName : material.Name,
            material.Albedo, material.Metallic, material.Roughness,
            material.Detail, material.DetailScale, material.Emissive, material.EmissiveIntensity);
    }
}

/// <summary>
/// One material-homogeneous piece of an equipment model. Geometry is baked into the model envelope
/// (metres, origin at the footprint base centre, +Y up) and shared across every station that uses the model.
/// </summary>
public sealed record EquipmentMeshPart(
    string Name,
    MeshData Mesh,
    Vector3D<float> LocalPosition,
    EquipmentMaterialSpec Material)
{
    public Quaternion<float> LocalRotation { get; init; } = Quaternion<float>.Identity;
    public Vector3D<float> LocalScale { get; init; } = Vector3D<float>.One;
    public int TriangleCount => Mesh.Indices.Length / 3;
}

/// <summary>Cached, immutable description of how one equipment model (at one detail level) should be drawn.</summary>
public sealed class EquipmentMeshDescriptor
{
    public required string CacheKey { get; init; }
    public string ModelId { get; init; } = "";
    public string Version { get; init; } = "";
    public string Source { get; init; } = "";
    public string Category { get; init; } = "";
    public EquipmentMeshKind Kind { get; init; } = EquipmentMeshKind.Unknown;
    public EquipmentDetailLevel Detail { get; init; } = EquipmentDetailLevel.Detailed;

    /// <summary>Model envelope (metres): X = width, Y = height, Z = depth. Parts are normalised to this box.</summary>
    public Vector3D<float> Envelope { get; init; } = new(1f, 1.8f, 1f);

    public IReadOnlyList<EquipmentMeshPart> Parts { get; init; } = Array.Empty<EquipmentMeshPart>();

    /// <summary>Short human-readable summary (e.g. which generator built the mesh).</summary>
    public string Summary { get; init; } = "";

    public bool IsPlaceholder => Kind != EquipmentMeshKind.Resolved;
    public bool IsSimplified => Detail == EquipmentDetailLevel.Simplified;
    public int VertexCount => Parts.Sum(p => p.Mesh.Vertices.Length);
    public int TriangleCount => Parts.Sum(p => p.TriangleCount);

    /// <summary>True when the nested model parts replace the legacy envelope box (real mesh or simplified silhouette).</summary>
    public bool HideEnvelopeBox => Parts.Count > 0 && Kind != EquipmentMeshKind.Unknown;
}

/// <summary>Muted category palette shared by simplified silhouettes and placeholder accents.</summary>
public static class EquipmentPalette
{
    public static readonly Vector4D<float> Conveyor = new(0.36f, 0.52f, 0.70f, 1f);
    public static readonly Vector4D<float> Inspection = new(0.28f, 0.56f, 0.58f, 1f);
    public static readonly Vector4D<float> Robotics = new(0.72f, 0.48f, 0.32f, 1f);
    public static readonly Vector4D<float> Machining = new(0.45f, 0.51f, 0.60f, 1f);
    public static readonly Vector4D<float> Packaging = new(0.62f, 0.53f, 0.40f, 1f);
    public static readonly Vector4D<float> Sorting = new(0.50f, 0.45f, 0.65f, 1f);
    public static readonly Vector4D<float> Cleaning = new(0.36f, 0.55f, 0.60f, 1f);
    public static readonly Vector4D<float> Marking = new(0.60f, 0.52f, 0.43f, 1f);

    /// <summary>Distinct, non-flashy colour per equipment category; unknown categories fall back to the resolved steel blue.</summary>
    public static Vector4D<float> CategoryColor(string? category) => (category ?? "").Trim().ToLowerInvariant() switch
    {
        "conveyor" or "transport" or "logistics" => Conveyor,
        "inspection" or "vision" or "quality" or "quality-gate" => Inspection,
        "robotics" or "robot" or "palletizing" => Robotics,
        "machining" or "cnc" or "machine-tool" => Machining,
        "packaging" or "packer" or "wrapper" => Packaging,
        "sorting" or "sorter" => Sorting,
        "cleaning" or "washer" => Cleaning,
        "marking" or "laser" => Marking,
        _ => PlantSceneBuilder.ResolvedColor
    };

    /// <summary>Amber-tinted category colour so placeholders still read as placeholders while hinting at their category.</summary>
    public static Vector4D<float> PlaceholderTint(string? category)
    {
        var c = CategoryColor(category);
        var amber = PlantSceneBuilder.PlaceholderColor;
        return new Vector4D<float>(
            amber.X * 0.55f + c.X * 0.45f,
            amber.Y * 0.55f + c.Y * 0.45f,
            amber.Z * 0.55f + c.Z * 0.45f,
            1f);
    }
}

/// <summary>
/// Builds <see cref="EquipmentMeshDescriptor"/> instances for library models from the real builtin sources:
/// <list type="bullet">
/// <item><c>builtin:scene/&lt;sceneId&gt;</c> generates the procedural scene headlessly
///   (<see cref="IndustrialSceneGenerator"/>) and extracts the equipment-ish parts for the model category
///   (e.g. conveyor parts from <c>inspection-line</c>, gantry + camera for vision, robot cell for palletizing),
///   normalised into the model envelope and merged per material;</item>
/// <item><c>builtin:equip/&lt;kind&gt;</c> builds a dedicated single-equipment procedural mesh (delta sorter,
///   carton case packer, stretch wrapper, CNC lathe, vertical machining centre, ultrasonic washer, laser marker)
///   from <see cref="MeshBuilder"/> primitives, fitted to the model envelope and grouped into material parts;</item>
/// <item><c>builtin:part/&lt;partId&gt;</c> uses <see cref="PartsLibrary"/> geometry; the <c>roller</c> part is
///   turned into a multi-roller conveyor bed with frame and legs built from the real roller mesh;</item>
/// <item><c>builtin:placeholder/...</c> keeps a box but improves it with a bevelled cabinet, plinth, cap and
///   category-coloured band (fallback for legacy manifests); unknown sources / ids fall back to the plain envelope box.</item>
/// </list>
/// The simplified LOD level produces a single category-coloured silhouette box per model.
/// </summary>
public static class EquipmentMeshFactory
{
    private const float MmToMetres = 0.001f;
    private static readonly Vector4D<float> PlinthColor = new(0.20f, 0.22f, 0.26f, 1f);
    private static readonly Vector4D<float> CapColor = new(0.30f, 0.32f, 0.36f, 1f);

    /// <summary>Cache key: model id + version (+ source / category / detail so manifest edits invalidate entries).</summary>
    public static string CacheKey(EquipmentModelDefinition? model, string? requestedId, EquipmentDetailLevel detail)
    {
        string id = model?.Id ?? requestedId ?? "";
        return $"{id}|{model?.Version ?? ""}|{model?.Source ?? ""}|{model?.Category ?? ""}|{detail}";
    }

    /// <summary>Model envelope in metres with the same fallbacks as <see cref="PlantSceneBuilder"/>.</summary>
    public static Vector3D<float> EnvelopeOf(EquipmentModelDefinition? model)
    {
        float w = model?.Footprint?.Width ?? 0f;
        float d = model?.Footprint?.Depth ?? 0f;
        float h = model?.Footprint?.Height ?? 0f;
        if (!(w > 0f)) w = StationFootprint.DefaultWidth;
        if (!(d > 0f)) d = StationFootprint.DefaultDepth;
        if (!(h > 0f)) h = PlantSceneBuilder.DefaultHeightMm;
        return new Vector3D<float>(w * MmToMetres, h * MmToMetres, d * MmToMetres);
    }

    /// <summary>Build a descriptor for <paramref name="model"/> (null → unknown fallback box). Never throws for bad sources.</summary>
    public static EquipmentMeshDescriptor Build(EquipmentModelDefinition? model, string? requestedId, EquipmentDetailLevel detail, string cacheKey)
    {
        var envelope = EnvelopeOf(model);
        string modelId = model?.Id ?? requestedId ?? "";
        string version = model?.Version ?? "";
        string source = model?.Source ?? "";
        string category = model?.Category ?? "";

        if (model == null)
            return UnknownDescriptor(cacheKey, modelId, version, envelope);

        bool placeholderSource = PlantSceneBuilder.IsPlaceholderSource(model.Source) || string.IsNullOrWhiteSpace(model.Source);
        if (placeholderSource)
            return BuildPlaceholder(model, cacheKey, envelope, detail);

        if (detail == EquipmentDetailLevel.Simplified)
        {
            var silhouette = BuildSilhouetteParts(envelope, EquipmentMeshKind.Resolved, category);
            return new EquipmentMeshDescriptor
            {
                CacheKey = cacheKey, ModelId = modelId, Version = version, Source = source, Category = category,
                Kind = EquipmentMeshKind.Resolved, Detail = detail, Envelope = envelope, Parts = silhouette,
                Summary = $"Simplified silhouette for {model.Id} ({category})"
            };
        }

        List<EquipmentMeshPart>? parts = null;
        string summary = "";
        if (model.Source.StartsWith(BuiltinEquipmentSources.PartPrefix, StringComparison.Ordinal))
        {
            string partId = model.Source[BuiltinEquipmentSources.PartPrefix.Length..];
            parts = BuildPartComposite(partId, model, envelope, out summary);
        }
        else if (model.Source.StartsWith(BuiltinEquipmentSources.ScenePrefix, StringComparison.Ordinal))
        {
            string sceneId = model.Source[BuiltinEquipmentSources.ScenePrefix.Length..];
            if (BuiltinEquipmentSources.TryGetSceneType(sceneId, out var sceneType))
                parts = BuildSceneComposite(sceneType, model, envelope, out summary);
        }
        else if (model.Source.StartsWith(BuiltinEquipmentSources.EquipPrefix, StringComparison.Ordinal))
        {
            string kind = model.Source[BuiltinEquipmentSources.EquipPrefix.Length..];
            if (BuiltinEquipmentSources.IsKnownEquipmentKind(kind))
                parts = BuildEquipComposite(kind, envelope, category, out summary);
        }

        if (parts == null || parts.Count == 0)
        {
            // Unknown builtin id or an external glTF path we cannot resolve here → documented placeholder stand-in.
            return BuildPlaceholder(model, cacheKey, envelope, detail);
        }

        return new EquipmentMeshDescriptor
        {
            CacheKey = cacheKey, ModelId = modelId, Version = version, Source = source, Category = category,
            Kind = EquipmentMeshKind.Resolved, Detail = detail, Envelope = envelope, Parts = parts,
            Summary = summary
        };
    }

    /// <summary>Fallback used when building a real source throws: placeholder shell (or plain unknown box).</summary>
    public static EquipmentMeshDescriptor BuildFallback(EquipmentModelDefinition? model, string? requestedId, EquipmentDetailLevel detail, string cacheKey)
    {
        var envelope = EnvelopeOf(model);
        if (model == null)
            return UnknownDescriptor(cacheKey, requestedId ?? "", "", envelope);
        return BuildPlaceholder(model, cacheKey, envelope, detail);
    }

    // ---------- fallback / placeholder / simplified ----------

    private static EquipmentMeshDescriptor UnknownDescriptor(string cacheKey, string modelId, string version, Vector3D<float> envelope)
    {
        // Unknown models keep the legacy plain red envelope box; the descriptor carries no nested parts so the
        // existing "unknown" visual stays untouched (and chromatically distinct).
        return new EquipmentMeshDescriptor
        {
            CacheKey = cacheKey, ModelId = modelId, Version = version, Kind = EquipmentMeshKind.Unknown,
            Detail = EquipmentDetailLevel.Detailed, Envelope = envelope, Parts = Array.Empty<EquipmentMeshPart>(),
            Summary = "Unknown model id (plain envelope box)"
        };
    }

    private static EquipmentMeshDescriptor BuildPlaceholder(EquipmentModelDefinition model, string cacheKey, Vector3D<float> envelope, EquipmentDetailLevel detail)
    {
        string category = model.Category ?? "";
        IReadOnlyList<EquipmentMeshPart> parts = detail == EquipmentDetailLevel.Simplified
            ? BuildSilhouetteParts(envelope, EquipmentMeshKind.Placeholder, category)
            : BuildPlaceholderShellParts(envelope, category);
        return new EquipmentMeshDescriptor
        {
            CacheKey = cacheKey, ModelId = model.Id, Version = model.Version ?? "", Source = model.Source ?? "",
            Category = category, Kind = EquipmentMeshKind.Placeholder, Detail = detail, Envelope = envelope,
            Parts = parts,
            Summary = detail == EquipmentDetailLevel.Simplified
                ? $"Simplified placeholder silhouette for {model.Id} ({category})"
                : $"Placeholder shell for {model.Id} ({category})"
        };
    }

    /// <summary>Bevelled cabinet with dark plinth / cap and a category-coloured band around the legacy amber box.</summary>
    private static IReadOnlyList<EquipmentMeshPart> BuildPlaceholderShellParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        float plinthH = MathF.Max(0.02f, MathF.Min(0.10f, h * 0.06f));
        float capH = MathF.Max(0.02f, MathF.Min(0.08f, h * 0.05f));
        float bandH = MathF.Max(0.03f, MathF.Min(0.12f, h * 0.08f));
        float bodyH = MathF.Max(0.05f, h - plinthH - capH);
        float bevel = MathF.Min(0.025f, MathF.Min(w, MathF.Min(bodyH, d)) * 0.06f);

        return new[]
        {
            new EquipmentMeshPart("Plinth", BoxMesh(w * 0.98f, plinthH, d * 0.98f, 0.008f),
                new Vector3D<float>(0f, plinthH * 0.5f, 0f),
                new EquipmentMaterialSpec("PlaceholderPlinth", PlinthColor, 0.45f, 0.55f, SurfaceDetail.PaintedMetal, 1.2f)),
            new EquipmentMeshPart("Cabinet", BoxMesh(w * 0.92f, bodyH, d * 0.92f, bevel),
                new Vector3D<float>(0f, plinthH + bodyH * 0.5f, 0f),
                new EquipmentMaterialSpec("PlantPlaceholder", PlantSceneBuilder.PlaceholderColor, 0.2f, 0.65f, SurfaceDetail.PaintedMetal, 1.4f)),
            new EquipmentMeshPart("CategoryBand", BoxMesh(w * 0.94f, bandH, d * 0.94f, 0.006f),
                new Vector3D<float>(0f, plinthH + bodyH * 0.72f, 0f),
                new EquipmentMaterialSpec("PlantCategoryBand", EquipmentPalette.PlaceholderTint(category), 0.25f, 0.5f, SurfaceDetail.PaintedMetal, 1.2f)),
            new EquipmentMeshPart("Cap", BoxMesh(w * 0.86f, capH, d * 0.86f, 0.008f),
                new Vector3D<float>(0f, h - capH * 0.5f, 0f),
                new EquipmentMaterialSpec("PlaceholderCap", CapColor, 0.5f, 0.45f, SurfaceDetail.BrushedMetal, 1.6f))
        };
    }

    /// <summary>Single-part LOD silhouette: one box with a small top step in the category colour.</summary>
    private static IReadOnlyList<EquipmentMeshPart> BuildSilhouetteParts(Vector3D<float> env, EquipmentMeshKind kind, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        float bodyH = h * 0.88f;
        float capH = h - bodyH;
        float bevel = MathF.Min(0.02f, MathF.Min(w, MathF.Min(bodyH, d)) * 0.03f);
        var mb = new MeshBuilder();
        mb.AddBox(new Vector3D<float>(0f, bodyH * 0.5f, 0f), new Vector3D<float>(w * 0.94f, bodyH, d * 0.94f), bevel);
        // Small raised step hints at the machine silhouette without adding a second material / batch.
        mb.AddBox(new Vector3D<float>(0f, bodyH + capH * 0.5f, 0f), new Vector3D<float>(w * 0.60f, capH, d * 0.60f), bevel * 0.5f);
        var material = new EquipmentMaterialSpec(
            kind == EquipmentMeshKind.Resolved ? "PlantLod_" + NormalizeCategory(category) : "PlantPlaceholderLod_" + NormalizeCategory(category),
            kind == EquipmentMeshKind.Resolved ? EquipmentPalette.CategoryColor(category) : EquipmentPalette.PlaceholderTint(category),
            0.15f, 0.60f, SurfaceDetail.PaintedMetal, 1.2f);
        return new[]
        {
            new EquipmentMeshPart("Silhouette", mb.Build(), new Vector3D<float>(0f, 0f, 0f), material)
        };
    }

    private static string NormalizeCategory(string? category)
    {
        var value = (category ?? "generic").Trim().ToLowerInvariant();
        if (value.Length == 0) return "generic";
        return new string(value.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
    }

    // ---------- builtin:scene/<sceneId> ----------

    private static List<EquipmentMeshPart>? BuildSceneComposite(IndustrialSceneType sceneType, EquipmentModelDefinition model, Vector3D<float> envelope, out string summary)
    {
        summary = "";
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions
        {
            SceneType = sceneType,
            IncludeAnimation = false,
            WorkpieceCount = 3,
            IncludeDefects = false
        });

        var roots = scene.SceneObjects.Where(vm => vm != null).ToList();
        var selected = SelectSceneRoots(roots, sceneType, model.Category);
        if (selected.Count == 0) return null;

        var pieces = new List<RawPiece>();
        foreach (var root in selected)
            CollectSubtree(root, Matrix4X4<float>.Identity, pieces);
        if (pieces.Count == 0) return null;

        var parts = pieces.Count == 0 ? null : NormalizeAndMerge(pieces, envelope);
        if (parts == null || parts.Count == 0) return null;
        summary = $"IndustrialSceneGenerator {BuiltinEquipmentSources.GetSceneId(sceneType)} ({string.Join(", ", selected.Select(v => v.SceneObject.Name))})";
        return parts;
    }

    private static List<SceneObjectViewModel> SelectSceneRoots(List<SceneObjectViewModel> roots, IndustrialSceneType sceneType, string? category)
    {
        string[] wanted = SelectScenePartNames(sceneType, category);
        if (wanted.Length > 0)
        {
            var byName = roots.ToDictionary(vm => vm.SceneObject.Name, StringComparer.Ordinal);
            var picked = new List<SceneObjectViewModel>();
            foreach (string name in wanted)
            {
                if (byName.TryGetValue(name, out var vm)) picked.Add(vm);
            }
            if (picked.Count > 0) return picked;
        }

        // Generic fallback: top-level equipment-ish parts, deterministic order, capped so huge scenes stay light.
        var excluded = new[] { "Factory_", "Floor_", "Wall_", "WP_", "Bin_", "Workpiece", "Part_", "Assembly_Defect", "Surface_", "Gauge_Defect" };
        return roots
            .Where(vm => !excluded.Any(prefix => vm.SceneObject.Name.StartsWith(prefix, StringComparison.Ordinal)))
            .OrderBy(vm => vm.SceneObject.Name, StringComparer.Ordinal)
            .Take(8)
            .ToList();
    }

    private static string[] SelectScenePartNames(IndustrialSceneType sceneType, string? category)
    {
        string cat = (category ?? "").Trim().ToLowerInvariant();
        bool conveyor = cat is "conveyor" or "transport" or "logistics";
        bool inspection = cat is "inspection" or "vision" or "quality" or "quality-gate";
        return sceneType switch
        {
            IndustrialSceneType.InspectionLine when conveyor => new[]
            {
                "Conveyor_Frame", "Conveyor_Skirt", "Conveyor_Belt", "Conveyor_Rollers", "Conveyor_Drive", "Conveyor_Guides"
            },
            IndustrialSceneType.InspectionLine when inspection => new[]
            {
                "Gantry_Frame", "Inspection_Camera", "Inspection_RingLight", "Inspection_RingLight_LED", "Inspection_LensGlass"
            },
            IndustrialSceneType.Palletizing when conveyor => new[] { "Infeed_Conveyor_Frame", "Infeed_Conveyor_Rollers" },
            IndustrialSceneType.Palletizing => new[]
            {
                "Robot_Base", "Robot_Arm", "Robot_Joints", "Robot_Tool", "Robot_Cable", "Pallet_Base"
            },
            _ => Array.Empty<string>()
        };
    }

    // ---------- builtin:part/<partId> ----------

    private static List<EquipmentMeshPart>? BuildPartComposite(string partId, EquipmentModelDefinition model, Vector3D<float> envelope, out string summary)
    {
        summary = "";
        var part = PartsLibrary.Find(partId);
        if (part == null) return null;

        string cat = (model.Category ?? "").Trim().ToLowerInvariant();
        bool conveyor = cat is "conveyor" or "transport" or "logistics";
        if (string.Equals(partId, "roller", StringComparison.Ordinal) && conveyor)
        {
            var conveyorParts = BuildRollerConveyor(part, envelope);
            if (conveyorParts != null && conveyorParts.Count > 0)
            {
                summary = "PartsLibrary 'roller' composite (multi-roller bed + frame)";
                return conveyorParts;
            }
        }

        SceneObjectViewModel built;
        try { built = part.Build(); }
        catch (Exception) { return null; }

        var pieces = new List<RawPiece>();
        CollectSubtree(built, Matrix4X4<float>.Identity, pieces);
        if (pieces.Count == 0) return null;
        var parts = NormalizeAndMerge(pieces, envelope);
        if (parts == null || parts.Count == 0) return null;
        summary = $"PartsLibrary '{part.Id}' ({part.TitleKey})";
        return parts;
    }

    /// <summary>Multi-roller conveyor bed assembled from the real <c>PartsLibrary</c> roller tube / shaft meshes.</summary>
    private static List<EquipmentMeshPart>? BuildRollerConveyor(PartDefinition roller, Vector3D<float> env)
    {
        SceneObjectViewModel built;
        try { built = roller.Build(); }
        catch (Exception) { return null; }

        MeshData? sleeve = null, shaft = null;
        EquipmentMaterialSpec sleeveMat = default, shaftMat = default;
        foreach (var child in built.Children)
        {
            var obj = child.SceneObject;
            if (obj.MeshBlueprint == null) continue;
            if (sleeve == null && string.Equals(obj.Name, "Sleeve", StringComparison.Ordinal))
            {
                sleeve = obj.MeshBlueprint;
                sleeveMat = EquipmentMaterialSpec.FromMaterial(obj.Material, "RollerSleeve");
            }
            else if (shaft == null && string.Equals(obj.Name, "Shaft", StringComparison.Ordinal))
            {
                shaft = obj.MeshBlueprint;
                shaftMat = EquipmentMaterialSpec.FromMaterial(obj.Material, "RollerShaft");
            }
        }
        if (sleeve == null || shaft == null) return null;

        float w = MathF.Max(env.X, 0.1f), h = MathF.Max(env.Y, 0.1f), d = MathF.Max(env.Z, 0.1f);
        float radius = MathF.Min(0.045f, MathF.Min(d, h) * 0.05f);
        radius = MathF.Max(radius, 0.01f);
        float top = MathF.Min(h, MathF.Max(h * 0.90f, radius * 2f + 0.14f));
        float axisY = top - radius;

        // Edge clearance for feet / rails keeps every box strictly inside the model envelope.
        float edge = MathF.Min(0.12f, d * 0.10f);
        float railDepth = MathF.Min(0.06f, edge);
        float railZ = d * 0.5f - edge * 0.5f - 0.005f;
        railZ = MathF.Max(railZ, railDepth * 0.5f + 0.01f);
        float rollerLen = MathF.Max(0.1f, 2f * (railZ - railDepth * 0.5f) - 0.02f);
        float railH = MathF.Max(0.05f, radius * 1.5f);
        float railY = MathF.Max(railH * 0.5f, axisY - radius - railH * 0.5f + 0.01f);
        float legH = MathF.Max(0.04f, railY - railH * 0.5f);

        // One merged mesh for the aluminium sleeves + frame, one for the steel shafts.
        var frameMb = new MeshBuilder();
        float railLen = MathF.Max(0.1f, w * 0.98f);
        float footSize = MathF.Min(edge, MathF.Min(0.12f, w * 0.12f));
        float legSize = MathF.Min(0.07f, MathF.Min(footSize, railLen * 0.1f));
        float legOffset = MathF.Max(0f, railLen * 0.5f - MathF.Max(footSize, legSize) * 0.5f - 0.005f);
        foreach (float sz in new[] { -1f, 1f })
        {
            frameMb.AddBox(new Vector3D<float>(0f, railY, sz * railZ), new Vector3D<float>(railLen, railH, railDepth), 0.008f);
            foreach (float sx in new[] { -1f, 1f })
            {
                float legX = sx * legOffset;
                frameMb.AddBox(new Vector3D<float>(legX, legH * 0.5f, sz * railZ), new Vector3D<float>(legSize, legH, legSize), 0.008f);
                frameMb.AddBox(new Vector3D<float>(legX, 0.012f, sz * railZ), new Vector3D<float>(footSize, 0.024f, footSize), 0.006f);
                frameMb.AddBox(new Vector3D<float>(legX, railY, 0f), new Vector3D<float>(MathF.Min(0.06f, legSize), railH * 0.8f, railZ * 2f), 0.006f);
            }
        }
        // Lower tie bar between the leg pairs for a bit of structure.
        foreach (float sz in new[] { -1f, 1f })
            frameMb.AddBox(new Vector3D<float>(0f, MathF.Max(0.05f, legH * 0.35f), sz * railZ), new Vector3D<float>(railLen * 0.92f, 0.035f, 0.035f), 0.005f);
        var frameMesh = frameMb.Build();

        var rollerAcc = new MeshAccumulator();
        var shaftAcc = new MeshAccumulator();
        rollerAcc.Append(frameMesh, Matrix4X4<float>.Identity);

        int count = (int)((w - 0.22f) / MathF.Max(radius * 3.2f, 0.11f)) + 1;
        count = Math.Clamp(count, 3, 48);
        float usable = MathF.Max(0.05f, w - 0.24f);
        float sleeveStretch = rollerLen / 0.50f;  // PartsLibrary sleeve height is 0.50 m
        float shaftStretch = rollerLen * 1.04f / 0.56f; // PartsLibrary shaft height is 0.56 m
        var rotateAxisToZ = Matrix4X4.CreateRotationX(-MathF.PI / 2f); // +Y → +Z (rolls across the bed)

        for (int i = 0; i < count; i++)
        {
            float x = count == 1 ? 0f : -usable * 0.5f + usable * i / (count - 1);
            var xf = Matrix4X4.CreateTranslation(x, axisY, 0f);
            rollerAcc.Append(sleeve, Matrix4X4.CreateScale(1f, sleeveStretch, 1f) * rotateAxisToZ * xf);
            shaftAcc.Append(shaft, Matrix4X4.CreateScale(1f, shaftStretch, 1f) * rotateAxisToZ * xf);
        }

        return new List<EquipmentMeshPart>
        {
            new("Rollers", rollerAcc.Build(), Vector3D<float>.Zero, sleeveMat),
            new("RollerShafts", shaftAcc.Build(), Vector3D<float>.Zero, shaftMat)
        };
    }

    // ---------- builtin:equip/<kind> (dedicated single-equipment procedural meshes) ----------

    private static readonly EquipmentMaterialSpec EquipSteel = new(
        "PlantMachineSteel", new Vector4D<float>(0.62f, 0.65f, 0.70f, 1f), 0.80f, 0.30f, SurfaceDetail.BrushedMetal, 1.6f);
    private static readonly EquipmentMaterialSpec EquipBase = new(
        "PlantMachineBase", new Vector4D<float>(0.20f, 0.22f, 0.26f, 1f), 0.45f, 0.55f, SurfaceDetail.PaintedMetal, 1.2f);
    private static readonly EquipmentMaterialSpec EquipChrome = new(
        "PlantMachineChrome", new Vector4D<float>(0.82f, 0.84f, 0.86f, 1f), 0.92f, 0.18f, SurfaceDetail.BrushedMetal, 2.0f);
    private static readonly EquipmentMaterialSpec EquipRubber = new(
        "PlantMachineRubber", new Vector4D<float>(0.10f, 0.11f, 0.12f, 1f), 0.0f, 0.90f, SurfaceDetail.Rubber, 1.0f);
    private static readonly EquipmentMaterialSpec EquipGlass = new(
        "PlantMachineGlass", new Vector4D<float>(0.28f, 0.46f, 0.54f, 1f), 0.10f, 0.12f, SurfaceDetail.WindowGlass, 1.0f);
    private static readonly EquipmentMaterialSpec EquipScreen = new(
        "PlantMachineScreen", new Vector4D<float>(0.05f, 0.10f, 0.12f, 1f), 0.10f, 0.18f, SurfaceDetail.Screen, 1.0f,
        new Vector3D<float>(0.25f, 0.85f, 0.75f), 1.6f);
    private static readonly EquipmentMaterialSpec EquipSignal = new(
        "PlantMachineSignal", new Vector4D<float>(0.95f, 0.62f, 0.15f, 1f), 0.10f, 0.35f, SurfaceDetail.None, 1.0f,
        new Vector3D<float>(1.0f, 0.55f, 0.10f), 1.4f);
    private static readonly EquipmentMaterialSpec EquipCardboard = new(
        "PlantMachineCardboard", new Vector4D<float>(0.62f, 0.48f, 0.30f, 1f), 0.02f, 0.85f, SurfaceDetail.Cardboard, 1.6f);
    private static readonly EquipmentMaterialSpec EquipWood = new(
        "PlantMachineWood", new Vector4D<float>(0.46f, 0.34f, 0.21f, 1f), 0.02f, 0.85f, SurfaceDetail.Wood, 1.4f);
    private static readonly EquipmentMaterialSpec EquipFilm = new(
        "PlantMachineFilm", new Vector4D<float>(0.72f, 0.86f, 0.90f, 1f), 0.05f, 0.22f, SurfaceDetail.None, 1.0f);
    private static readonly EquipmentMaterialSpec EquipSafety = new(
        "PlantMachineSafety", new Vector4D<float>(0.90f, 0.68f, 0.16f, 1f), 0.20f, 0.50f, SurfaceDetail.PaintedMetal, 1.2f);
    private static readonly EquipmentMaterialSpec EquipLiquid = new(
        "PlantMachineLiquid", new Vector4D<float>(0.14f, 0.40f, 0.48f, 1f), 0.10f, 0.15f, SurfaceDetail.None, 1.0f);
    private static readonly EquipmentMaterialSpec EquipCoolant = new(
        "PlantMachineCoolant", new Vector4D<float>(0.16f, 0.36f, 0.50f, 1f), 0.30f, 0.45f, SurfaceDetail.PaintedMetal, 1.2f);
    private static readonly EquipmentMaterialSpec EquipLaser = new(
        "PlantMachineLaser", new Vector4D<float>(0.55f, 0.12f, 0.10f, 1f), 0.10f, 0.25f, SurfaceDetail.None, 1.0f,
        new Vector3D<float>(1.0f, 0.18f, 0.12f), 2.2f);
    private static readonly EquipmentMaterialSpec EquipStop = new(
        "PlantMachineStop", new Vector4D<float>(0.80f, 0.14f, 0.12f, 1f), 0.10f, 0.40f, SurfaceDetail.None, 1.0f,
        new Vector3D<float>(0.80f, 0.10f, 0.08f), 0.5f);

    private static EquipmentMaterialSpec EquipBody(string category)
        => new("PlantMachineBody", EquipmentPalette.CategoryColor(category), 0.35f, 0.45f, SurfaceDetail.PaintedMetal, 1.2f);

    /// <summary>One material-coherent part being accumulated for a procedural equipment mesh.</summary>
    private sealed class EquipPartSet
    {
        private readonly List<(string Name, EquipmentMaterialSpec Material, MeshBuilder Mesh)> _parts = new();

        public MeshBuilder Part(string name, EquipmentMaterialSpec material)
        {
            for (int i = 0; i < _parts.Count; i++)
                if (string.Equals(_parts[i].Name, name, StringComparison.Ordinal)) return _parts[i].Mesh;
            var mesh = new MeshBuilder();
            _parts.Add((name, material, mesh));
            return mesh;
        }

        public List<EquipmentMeshPart> Build()
        {
            var result = new List<EquipmentMeshPart>(_parts.Count);
            foreach (var (name, material, mesh) in _parts)
            {
                if (mesh.TriangleCount == 0) continue;
                result.Add(new EquipmentMeshPart(name, mesh.Build(), Vector3D<float>.Zero, material));
            }
            return result;
        }
    }

    private enum CylinderAxis
    {
        X,
        Y,
        Z
    }

    private static void AddBox(MeshBuilder mb, float cx, float cy, float cz, float w, float h, float d,
        float bevel = 0.01f, Matrix4X4<float>? xf = null)
        => mb.AddBox(new Vector3D<float>(cx, cy, cz), new Vector3D<float>(w, h, d), bevel, xf);

    /// <summary>Cylinder centred at <paramref name="center"/> with its axis along X, Y or Z.</summary>
    private static void AddCylinder(MeshBuilder mb, Vector3D<float> center, float radius, float height,
        CylinderAxis axis = CylinderAxis.Y, int segments = 20, float bevel = 0.006f)
    {
        var rotation = axis switch
        {
            CylinderAxis.X => Matrix4X4.CreateRotationZ(MathF.PI * 0.5f),
            CylinderAxis.Z => Matrix4X4.CreateRotationX(MathF.PI * 0.5f),
            _ => Matrix4X4<float>.Identity
        };
        // MeshBuilder applies the optional matrix after translating to the centre, so rotate first then translate.
        mb.AddCylinder(Vector3D<float>.Zero, radius, height, segments, bevel, rotation * Matrix4X4.CreateTranslation(center));
    }

    private static List<EquipmentMeshPart>? BuildEquipComposite(string kind, Vector3D<float> envelope, string category, out string summary)
    {
        var env = new Vector3D<float>(MathF.Max(envelope.X, 0.02f), MathF.Max(envelope.Y, 0.02f), MathF.Max(envelope.Z, 0.02f));
        List<EquipmentMeshPart>? parts = kind switch
        {
            "sorter-delta" => BuildDeltaSorterParts(env, category),
            "packer-carton" => BuildCasePackerParts(env, category),
            "wrapper-stretch" => BuildStretchWrapperParts(env, category),
            "cnc-lathe" => BuildCncLatheParts(env, category),
            "cnc-vmc850" => BuildCncVmcParts(env, category),
            "washer-ultrasonic" => BuildUltrasonicWasherParts(env, category),
            "marker-laser" => BuildLaserMarkerParts(env, category),
            _ => null
        };
        if (parts == null || parts.Count == 0)
        {
            summary = "";
            return null;
        }
        summary = $"Procedural equipment '{kind}' ({parts.Count} parts: {string.Join(", ", parts.Select(p => p.Name))})";
        return parts;
    }

    /// <summary>Delta sorter: base plinth, central cabinet, four angled chute arms with side walls, four collection bins and an indicator post.</summary>
    private static List<EquipmentMeshPart> BuildDeltaSorterParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        float plinthH = h * 0.08f;
        float cabW = w * 0.44f, cabD = d * 0.44f, cabH = h * 0.28f;
        float cabTop = plinthH + cabH;
        float binH = h * 0.20f, binTop = plinthH + binH;
        float binSizeW = w * 0.24f, binSizeD = d * 0.24f;

        AddBox(set.Part("Base", EquipBase), 0f, plinthH * 0.5f, 0f, w * 0.58f, plinthH, d * 0.58f, MathF.Min(0.02f, plinthH * 0.25f));
        AddBox(set.Part("Cabinet", body), 0f, plinthH + cabH * 0.5f, 0f, cabW, cabH, cabD, MathF.Min(0.04f, MathF.Min(cabW, MathF.Min(cabH, cabD)) * 0.12f));

        var chutes = set.Part("Chutes", EquipSteel);
        AddBox(chutes, 0f, cabTop + h * 0.012f, 0f, cabW * 1.08f, h * 0.024f, cabD * 1.08f, 0.01f);

        var bins = set.Part("Bins", body);
        var liners = set.Part("BinLiners", EquipBase);
        float yA = cabTop + h * 0.01f, yB = binTop + h * 0.03f;
        (float X, float Z)[] dirs = { (1f, 0f), (0f, 1f), (-1f, 0f), (0f, -1f) };
        foreach (var (ux, uz) in dirs)
        {
            // Chute arm sloping down from the cabinet top to the bin.
            var a = new Vector3D<float>(ux * w * 0.16f, yA, uz * d * 0.16f);
            var b = new Vector3D<float>(ux * w * 0.335f, yB, uz * d * 0.335f);
            float chuteW = w * 0.12f;
            chutes.AddBar(a, b, chuteW, h * 0.022f, 0.008f);
            float tx = -uz, tz = ux;
            var side = new Vector3D<float>(tx * chuteW * 0.5f, 0f, tz * chuteW * 0.5f);
            chutes.AddBar(a + side, b + side, w * 0.022f, h * 0.045f, 0.006f);
            chutes.AddBar(a - side, b - side, w * 0.022f, h * 0.045f, 0.006f);

            float bx = ux * w * 0.35f, bz = uz * d * 0.35f;
            AddBox(bins, bx, plinthH + binH * 0.5f, bz, binSizeW, binH, binSizeD, MathF.Min(0.02f, binH * 0.15f));
            AddBox(liners, bx, binTop + h * 0.002f, bz, binSizeW * 0.78f, h * 0.016f, binSizeD * 0.78f, 0.006f);
        }

        // Small indicator post at the back-left corner.
        float postX = -w * 0.42f, postZ = -d * 0.42f;
        AddBox(set.Part("Base", EquipBase), postX, h * 0.015f, postZ, w * 0.10f, h * 0.03f, d * 0.10f, 0.008f);
        AddCylinder(set.Part("IndicatorPost", EquipSteel), new Vector3D<float>(postX, h * 0.45f, postZ), w * 0.022f, h * 0.90f, CylinderAxis.Y, 16, 0.004f);
        AddCylinder(set.Part("IndicatorLight", EquipSignal), new Vector3D<float>(postX, h * 0.92f, postZ), w * 0.042f, h * 0.035f, CylinderAxis.Y, 16, 0.008f);
        return set.Build();
    }

    /// <summary>Carton case packer: conveyor bed on legs, portal gantry with sealing head, carton magazine with blanks and a control box.</summary>
    private static List<EquipmentMeshPart> BuildCasePackerParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        var frame = set.Part("Frame", EquipSteel);
        var rubber = set.Part("Belt", EquipRubber);
        var cartons = set.Part("Cartons", EquipCardboard);
        var feet = set.Part("Feet", EquipBase);

        // Conveyor bed along X.
        float beltTop = h * 0.44f, beltTh = h * 0.022f;
        float zc = d * 0.12f, beltD = d * 0.30f, beltW = w * 0.86f;
        AddBox(rubber, 0f, beltTop - beltTh * 0.5f, zc, beltW, beltTh, beltD, 0.008f);

        float railW = d * 0.035f, railH = h * 0.045f;
        float railZ = zc + beltD * 0.5f + railW * 0.5f;
        float railY = beltTop - railH * 0.55f;
        float legH = MathF.Max(0.02f, railY - railH * 0.5f);
        foreach (float sz in new[] { -1f, 1f })
        {
            float rz = zc + sz * railZ;
            AddBox(frame, 0f, railY, rz, w * 0.90f, railH, railW, 0.008f);
            foreach (float sx in new[] { -1f, 1f })
            {
                float lx = sx * w * 0.40f;
                AddBox(frame, lx, legH * 0.5f, rz, w * 0.034f, legH, d * 0.04f, 0.008f);
                AddBox(feet, lx, h * 0.0075f, rz, w * 0.055f, h * 0.015f, d * 0.06f, 0.006f);
            }
            float lxTie = w * 0.40f;
            AddBox(frame, lxTie, legH * 0.30f, zc, w * 0.022f, h * 0.022f, railZ * 2f, 0.006f);
            AddBox(frame, -lxTie, legH * 0.30f, zc, w * 0.022f, h * 0.022f, railZ * 2f, 0.006f);
        }

        // Carton riding on the belt (with a tape seam).
        float cartonW = w * 0.16f, cartonH = h * 0.15f, cartonD = d * 0.22f, cartonX = -w * 0.20f;
        AddBox(cartons, cartonX, beltTop + cartonH * 0.5f, zc, cartonW, cartonH, cartonD, 0.012f);
        AddBox(cartons, cartonX, beltTop + cartonH + h * 0.002f, zc, cartonW * 0.18f, h * 0.005f, cartonD * 1.02f, 0.002f);

        // Portal gantry straddling the belt with carriage, sealing head, guide rods and heat-seal bar.
        float xG = w * 0.10f;
        float beamY = h * 0.875f, beamH = h * 0.055f, colTop = beamY - beamH * 0.5f;
        float colZOff = beltD * 0.5f + d * 0.075f;
        foreach (float sz in new[] { -1f, 1f })
            AddBox(frame, xG, colTop * 0.5f, zc + sz * colZOff, w * 0.045f, colTop, d * 0.05f, 0.01f);
        AddBox(frame, xG, beamY, zc, w * 0.055f, beamH, colZOff * 2f + d * 0.05f, 0.01f);
        float carriageY = colTop - h * 0.0375f;
        AddBox(set.Part("Gantry", body), xG, carriageY, zc, w * 0.13f, h * 0.075f, d * 0.22f, 0.012f);
        var head = set.Part("SealingHead", EquipChrome);
        float headY = carriageY - h * 0.08f;
        AddBox(head, xG, headY, zc, w * 0.095f, h * 0.085f, d * 0.17f, 0.012f);
        foreach (float sx in new[] { -1f, 1f })
            AddCylinder(head, new Vector3D<float>(xG + sx * w * 0.062f, carriageY - h * 0.05f, zc), w * 0.012f, h * 0.115f, CylinderAxis.Y, 12, 0.003f);
        AddBox(head, xG, headY - h * 0.0425f - h * 0.03f, zc, w * 0.03f, h * 0.06f, d * 0.16f, 0.008f);

        // Carton magazine with stacked flat blanks.
        float xM = -w * 0.24f, zM = -d * 0.26f, magHalfW = w * 0.17f, magHalfD = d * 0.14f, rackH = h * 0.50f;
        foreach (float sx in new[] { -1f, 1f })
        {
            foreach (float sz in new[] { -1f, 1f })
                AddBox(frame, xM + sx * magHalfW, rackH * 0.5f, zM + sz * magHalfD, w * 0.022f, rackH, d * 0.022f, 0.006f);
            AddBox(frame, xM + sx * magHalfW, rackH, zM, w * 0.025f, h * 0.025f, magHalfD * 2f + d * 0.022f, 0.006f);
        }
        foreach (float sz in new[] { -1f, 1f })
            AddBox(frame, xM, rackH, zM + sz * magHalfD, magHalfW * 2f + w * 0.022f, h * 0.025f, d * 0.025f, 0.006f);
        for (int i = 0; i < 4; i++)
        {
            float bx = xM + (i % 2 == 0 ? -w * 0.006f : w * 0.006f);
            AddBox(cartons, bx, h * (0.10f + i * 0.07f), zM, w * 0.30f, h * 0.024f, d * 0.24f, 0.008f);
        }

        // Control box on a pedestal with screen and buttons, plus a stack light on the gantry beam.
        float xC = w * 0.38f, zC = d * 0.36f;
        AddBox(frame, xC, h * 0.2675f, zC, w * 0.035f, h * 0.535f, d * 0.04f, 0.008f);
        AddBox(set.Part("ControlBox", body), xC, h * 0.63f, zC, w * 0.15f, h * 0.19f, d * 0.10f, 0.015f);
        float panelFront = zC + d * 0.05f;
        AddBox(set.Part("Screen", EquipScreen), xC, h * 0.65f, panelFront + d * 0.007f, w * 0.105f, h * 0.095f, d * 0.014f, 0.004f);
        var beacon = set.Part("Beacon", EquipSignal);
        foreach (float dx in new[] { -0.045f, 0.005f })
            AddBox(beacon, xC + dx * w, h * 0.565f, panelFront + d * 0.008f, w * 0.032f, h * 0.028f, d * 0.014f, 0.004f);
        float beamTop = beamY + beamH * 0.5f;
        AddCylinder(frame, new Vector3D<float>(xG, beamTop + h * 0.025f, zc), w * 0.012f, h * 0.05f, CylinderAxis.Y, 12, 0.003f);
        AddCylinder(beacon, new Vector3D<float>(xG, beamTop + h * 0.0675f, zc), w * 0.024f, h * 0.035f, CylinderAxis.Y, 16, 0.008f);
        return set.Build();
    }

    /// <summary>Stretch wrapper: round base + turntable, pallet load wrapped in film, film mast with carriage and roll, safety ring with posts.</summary>
    private static List<EquipmentMeshPart> BuildStretchWrapperParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        float minW = MathF.Min(w, d);
        var set = new EquipPartSet();
        var body = EquipBody(category);
        var basePart = set.Part("Base", EquipBase);

        float flangeH = h * 0.02f, baseTop = h * 0.07f;
        AddCylinder(basePart, new Vector3D<float>(0f, flangeH * 0.5f, 0f), minW * 0.36f, flangeH, CylinderAxis.Y, 36, 0.006f);
        AddCylinder(basePart, new Vector3D<float>(0f, (flangeH + baseTop) * 0.5f, 0f), minW * 0.33f, baseTop - flangeH, CylinderAxis.Y, 36, 0.01f);

        float ttH = h * 0.028f, ttTop = baseTop + ttH;
        AddCylinder(set.Part("Turntable", EquipSteel), new Vector3D<float>(0f, baseTop + ttH * 0.5f, 0f), minW * 0.30f, ttH, CylinderAxis.Y, 36, 0.008f);

        float side = minW * 0.40f, palletH = h * 0.036f, loadH = h * 0.26f;
        AddBox(set.Part("Pallet", EquipWood), 0f, ttTop + palletH * 0.5f, 0f, side, palletH, side, 0.012f);
        float loadBottom = ttTop + palletH;
        var load = set.Part("Load", EquipCardboard);
        AddBox(load, 0f, loadBottom + loadH * 0.5f, 0f, side * 0.86f, loadH * 0.94f, side * 0.86f, 0.018f);
        AddBox(load, 0f, loadBottom + loadH * 0.47f, 0f, side * 0.885f, h * 0.010f, side * 0.885f, 0.004f);

        float filmBottom = loadBottom + h * 0.01f, filmH = MathF.Max(h * 0.01f, loadH * 0.94f - h * 0.01f);
        set.Part("FilmWrap", EquipFilm).AddTube(new Vector3D<float>(0f, filmBottom + filmH * 0.5f, 0f), minW * 0.2975f, minW * 0.2875f, filmH, 36);

        float mastX = -w * 0.40f, mastTop = h * 0.90f;
        var mast = set.Part("Mast", body);
        AddBox(mast, mastX, mastTop * 0.5f, 0f, w * 0.06f, mastTop, d * 0.08f, 0.015f);
        AddBox(mast, mastX, mastTop + h * 0.0125f, 0f, w * 0.08f, h * 0.025f, d * 0.10f, 0.008f);
        AddBox(basePart, mastX, h * 0.0125f, 0f, w * 0.14f, h * 0.025f, d * 0.16f, 0.008f);
        float carriageY = h * 0.46f, rollR = MathF.Min(minW * 0.05f, h * 0.04f), rollLen = d * 0.12f;
        AddBox(mast, mastX, carriageY, 0f, w * 0.09f, h * 0.075f, d * 0.11f, 0.012f);
        float rollX = mastX + w * 0.03f + rollR + w * 0.012f;
        var arm = set.Part("FilmArm", EquipSteel);
        arm.AddBar(new Vector3D<float>(mastX, carriageY, 0f), new Vector3D<float>(rollX, carriageY, 0f), w * 0.03f, h * 0.03f, 0.006f);
        AddCylinder(arm, new Vector3D<float>(rollX, carriageY, 0f), minW * 0.012f, rollLen * 1.35f, CylinderAxis.Z, 12, 0.003f);
        AddCylinder(set.Part("FilmRoll", EquipFilm), new Vector3D<float>(rollX, carriageY, 0f), rollR, rollLen, CylinderAxis.Z, 20, 0.008f);

        // Safety ring arc with posts at the front/sides (gap at the back where the mast stands).
        float ringR = minW * 0.43f, ringY = h * 0.115f, tubeR = minW * 0.011f;
        var safety = set.Part("SafetyRing", EquipSafety);
        var arc = new List<Vector3D<float>>();
        const int arcSegments = 16;
        for (int i = 0; i <= arcSegments; i++)
        {
            float a = (-130f + 260f * i / arcSegments) * (MathF.PI / 180f);
            arc.Add(new Vector3D<float>(ringR * MathF.Cos(a), ringY, ringR * MathF.Sin(a)));
        }
        safety.AddTubePath(arc, tubeR, 8, true);
        float postH = h * 0.14f;
        foreach (float deg in new[] { -130f, -45f, 45f, 130f })
        {
            float a = deg * (MathF.PI / 180f);
            AddCylinder(safety, new Vector3D<float>(ringR * MathF.Cos(a), postH * 0.5f, ringR * MathF.Sin(a)), minW * 0.018f, postH, CylinderAxis.Y, 14, 0.006f);
        }
        return set.Build();
    }

    /// <summary>CNC lathe: enclosed base with sliding-door window, visible spindle/chuck with jaws, control panel on an arm and chip tray.</summary>
    private static List<EquipmentMeshPart> BuildCncLatheParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        var basePart = set.Part("Base", EquipBase);
        var enclosure = set.Part("Enclosure", body);
        var trim = set.Part("DoorFrame", EquipBase);
        var steel = set.Part("ChipTray", EquipSteel);
        var spindle = set.Part("Spindle", EquipSteel);
        var jaws = set.Part("ChuckJaws", EquipChrome);

        float plinthH = h * 0.07f, zc = -d * 0.04f, encW = w * 0.92f, encD = d * 0.78f;
        float encFront = zc + encD * 0.5f;
        float lowTop = h * 0.34f, roofBottom = h * 0.80f, roofTop = h * 0.87f, wallT = w * 0.055f;

        AddBox(basePart, 0f, plinthH * 0.5f, zc, w * 0.94f, plinthH, d * 0.86f, 0.015f);
        AddBox(enclosure, 0f, (plinthH + lowTop) * 0.5f, zc, encW, lowTop - plinthH, encD, 0.03f);
        float upperH = roofBottom - lowTop, upperMid = (lowTop + roofBottom) * 0.5f;
        AddBox(enclosure, 0f, upperMid, zc - encD * 0.5f + wallT * 0.5f, encW, upperH, wallT, 0.015f);
        AddBox(enclosure, -encW * 0.5f + wallT * 0.5f, upperMid, zc, wallT, upperH, encD, 0.015f);
        AddBox(enclosure, encW * 0.5f - wallT * 0.5f, upperMid, zc, wallT, upperH, encD, 0.015f);
        AddBox(enclosure, 0f, (roofBottom + roofTop) * 0.5f, zc, encW, roofTop - roofBottom, encD, 0.025f);

        // Sliding door on the right with a framed window, divider post, rails and handle.
        float doorX = w * 0.15f, doorW = w * 0.56f, doorH = (roofBottom - lowTop) * 0.955f, doorMidY = (lowTop + roofBottom) * 0.5f;
        AddBox(trim, -w * 0.15f, doorMidY, encFront, w * 0.035f, roofBottom - lowTop, d * 0.05f, 0.01f);
        AddBox(trim, doorX, doorMidY, encFront + d * 0.008f, doorW, doorH, d * 0.03f, 0.015f);
        AddBox(set.Part("Window", EquipGlass), doorX, doorMidY + h * 0.01f, encFront + d * 0.028f, doorW * 0.785f, doorH * 0.75f, d * 0.012f, 0.006f);
        AddBox(steel, doorX - doorW * 0.385f, doorMidY + h * 0.01f, encFront + d * 0.038f, w * 0.02f, h * 0.16f, d * 0.025f, 0.006f);
        AddBox(trim, doorX, roofBottom - h * 0.017f, encFront + d * 0.005f, doorW * 1.07f, h * 0.018f, d * 0.035f, 0.005f);
        AddBox(trim, doorX, lowTop + h * 0.017f, encFront + d * 0.005f, doorW * 1.07f, h * 0.018f, d * 0.035f, 0.005f);
        for (int i = 0; i < 3; i++)
            AddBox(trim, -w * 0.25f, h * (0.20f + i * 0.035f), encFront + d * 0.004f, w * 0.22f, h * 0.012f, d * 0.012f, 0.004f);

        // Spindle / chuck visible in the open left bay.
        float spX = -w * 0.285f, spY = doorMidY, spZ = encFront - d * 0.03f, spR = h * 0.115f, spLen = d * 0.14f;
        AddCylinder(spindle, new Vector3D<float>(spX, spY, spZ), spR, spLen, CylinderAxis.Z, 30, 0.014f);
        float chuckFront = spZ + spLen * 0.5f;
        AddCylinder(spindle, new Vector3D<float>(spX, spY, chuckFront - d * 0.006f), spR * 1.04f, d * 0.024f, CylinderAxis.Z, 30, 0.008f);
        float jawZ = chuckFront + d * 0.014f;
        for (int i = 0; i < 3; i++)
        {
            float a = (90f + i * 120f) * (MathF.PI / 180f);
            var inner = new Vector3D<float>(spX + MathF.Cos(a) * spR * 0.30f, spY + MathF.Sin(a) * spR * 0.30f, jawZ);
            var outer = new Vector3D<float>(spX + MathF.Cos(a) * spR * 0.86f, spY + MathF.Sin(a) * spR * 0.86f, jawZ);
            jaws.AddBar(inner, outer, spR * 0.40f, d * 0.032f, 0.006f);
        }
        AddCylinder(basePart, new Vector3D<float>(spX, spY, chuckFront + d * 0.006f), spR * 0.28f, d * 0.024f, CylinderAxis.Z, 20, 0.004f);

        // Slide-out chip tray at the front bottom.
        float trayW = w * 0.62f, trayX = -w * 0.06f, trayZ = encFront + d * 0.065f, trayD = d * 0.11f, trayY = h * 0.085f;
        AddBox(steel, trayX, trayY, trayZ, trayW, h * 0.022f, trayD, 0.008f);
        AddBox(steel, trayX, trayY + h * 0.023f, trayZ + trayD * 0.5f - d * 0.009f, trayW, h * 0.055f, d * 0.018f, 0.006f);
        foreach (float sx in new[] { -1f, 1f })
            AddBox(steel, trayX + sx * (trayW * 0.5f - w * 0.01f), trayY + h * 0.023f, trayZ, w * 0.02f, h * 0.05f, trayD, 0.006f);

        // Control panel on an arm at the front right.
        float panelX = w * 0.30f, panelY = h * 0.68f, panelW = w * 0.21f, panelH = h * 0.17f, panelD = d * 0.05f, panelZ = encFront + d * 0.105f;
        set.Part("ControlArm", EquipSteel).AddBar(
            new Vector3D<float>(w * 0.36f, h * 0.66f, encFront - d * 0.005f),
            new Vector3D<float>(panelX, panelY, panelZ - panelD * 0.35f), w * 0.035f, h * 0.035f, 0.008f);
        AddBox(set.Part("ControlPanel", body), panelX, panelY, panelZ, panelW, panelH, panelD, 0.015f);
        float panelFront = panelZ + panelD * 0.5f;
        AddBox(set.Part("Screen", EquipScreen), panelX, panelY + panelH * 0.08f, panelFront + d * 0.006f, panelW * 0.72f, panelH * 0.56f, d * 0.012f, 0.004f);
        var buttons = set.Part("PanelButtons", EquipSignal);
        foreach (float dx in new[] { -0.06f, -0.01f })
            AddBox(buttons, panelX + dx * w, panelY - panelH * 0.33f, panelFront + d * 0.006f, w * 0.03f, h * 0.026f, d * 0.012f, 0.004f);
        AddCylinder(buttons, new Vector3D<float>(-w * 0.34f, roofTop + h * 0.0125f, zc), w * 0.02f, h * 0.025f, CylinderAxis.Y, 14, 0.006f);
        return set.Build();
    }

    /// <summary>Vertical machining centre: enclosure with sliding door window, open machining bay with spindle head column and worktable, control panel with screen and coolant tank.</summary>
    private static List<EquipmentMeshPart> BuildCncVmcParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        var basePart = set.Part("Base", EquipBase);
        var enclosure = set.Part("Enclosure", body);
        var steel = set.Part("Worktable", EquipSteel);
        var chrome = set.Part("ToolHolder", EquipChrome);

        float plinthH = h * 0.05f, castingTop = h * 0.16f;
        float enclLeft = -w * 0.43f, enclRight = w * 0.43f, enclBack = -d * 0.45f, enclFront = d * 0.24f;
        float roofBottom = h * 0.86f, enclTop = h * 0.94f, deckBottom = h * 0.16f, deckTop = h * 0.24f;
        float fasciaBottom = h * 0.78f, sillTop = h * 0.34f, wallT = w * 0.07f;

        AddBox(basePart, 0f, plinthH * 0.5f, -d * 0.04f, w * 0.94f, plinthH, d * 0.90f, 0.015f);
        AddBox(basePart, 0f, (plinthH + castingTop) * 0.5f, -d * 0.10f, w * 0.88f, castingTop - plinthH, d * 0.76f, 0.02f);

        float enclMidZ = (enclBack + enclFront) * 0.5f, enclD = enclFront - enclBack;
        float upperH = enclTop - deckBottom, upperMid = (deckBottom + enclTop) * 0.5f;
        AddBox(enclosure, 0f, upperMid, enclBack + d * 0.035f, w * 0.86f, upperH, d * 0.07f, 0.02f);
        AddBox(enclosure, enclLeft + wallT * 0.5f, upperMid, enclMidZ, wallT, upperH, enclD, 0.02f);
        AddBox(enclosure, enclRight - wallT * 0.5f, upperMid, enclMidZ, wallT, upperH, enclD, 0.02f);
        AddBox(enclosure, 0f, (roofBottom + enclTop) * 0.5f, enclMidZ, w * 0.86f, enclTop - roofBottom, enclD, 0.025f);
        AddBox(enclosure, 0f, (deckBottom + deckTop) * 0.5f, enclMidZ, w * 0.86f, deckTop - deckBottom, enclD, 0.02f);
        AddBox(enclosure, 0f, (fasciaBottom + roofBottom) * 0.5f, enclFront - d * 0.025f, w * 0.86f, roofBottom - fasciaBottom, d * 0.05f, 0.015f);
        AddBox(enclosure, 0f, (deckTop + sillTop) * 0.5f, enclFront - d * 0.025f, w * 0.86f, sillTop - deckTop, d * 0.05f, 0.015f);

        // Spindle head column + spindle head inside the open left bay.
        float colX = -w * 0.17f, colZ = enclBack + d * 0.15f, colW = w * 0.15f, colD = d * 0.16f;
        AddBox(enclosure, colX, (deckTop + roofBottom) * 0.5f, colZ, colW, roofBottom - deckTop, colD, 0.02f);
        float headY = h * 0.66f, headZ = -d * 0.16f;
        AddBox(enclosure, colX, headY, headZ, w * 0.20f, h * 0.14f, d * 0.22f, 0.02f);

        // Door slid open to the right, window glass, track and handle.
        float doorX = w * 0.19f, doorY = h * 0.56f;
        AddBox(set.Part("DoorFrame", EquipBase), doorX, doorY, enclFront + d * 0.01f, w * 0.34f, h * 0.44f, d * 0.03f, 0.015f);
        AddBox(set.Part("Window", EquipGlass), doorX, doorY + h * 0.008f, enclFront + d * 0.03f, w * 0.25f, h * 0.34f, d * 0.014f, 0.006f);

        // Worktable on a saddle above the deck, T-slots, vise + workpiece.
        float tableW = w * 0.34f, tableD = d * 0.24f, tableY = h * 0.415f;
        AddBox(steel, colX, tableY, 0f, tableW, h * 0.05f, tableD, 0.015f);
        AddBox(basePart, colX, h * 0.315f, 0f, w * 0.22f, h * 0.15f, d * 0.28f, 0.015f);
        for (int i = -1; i <= 1; i++)
            AddBox(basePart, colX, h * 0.4425f, i * d * 0.06f, tableW * 0.90f, h * 0.006f, d * 0.012f, 0.002f);
        AddBox(steel, colX, h * 0.4675f, 0f, w * 0.10f, h * 0.045f, d * 0.10f, 0.012f);
        AddBox(chrome, colX, h * 0.5075f, 0f, w * 0.06f, h * 0.035f, d * 0.06f, 0.008f);

        // Spindle nose, tool holder and column guide rails.
        var spindleNose = set.Part("SpindleNose", EquipSteel);
        AddCylinder(spindleNose, new Vector3D<float>(colX, h * 0.565f, headZ), w * 0.045f, h * 0.07f, CylinderAxis.Y, 24, 0.01f);
        AddCylinder(chrome, new Vector3D<float>(colX, h * 0.51f, headZ), w * 0.025f, h * 0.04f, CylinderAxis.Y, 20, 0.006f);
        foreach (float sx in new[] { -1f, 1f })
            AddBox(spindleNose, colX + sx * w * 0.05f, h * 0.55f, colZ + colD * 0.5f + d * 0.015f, w * 0.025f, h * 0.46f, d * 0.03f, 0.006f);

        // Control panel on an arm, screen, buttons and emergency stop.
        float panelX = w * 0.30f, panelY = h * 0.64f, panelW = w * 0.24f, panelH = h * 0.20f, panelD = d * 0.08f, panelZ = enclFront + d * 0.14f;
        var hardware = set.Part("Hardware", EquipSteel);
        hardware.AddBar(new Vector3D<float>(w * 0.40f, h * 0.62f, enclFront), new Vector3D<float>(panelX, panelY, panelZ - panelD * 0.35f), w * 0.035f, h * 0.035f, 0.008f);
        AddBox(hardware, doorX - w * 0.13f, doorY, enclFront + d * 0.04f, w * 0.018f, h * 0.15f, d * 0.022f, 0.005f);
        AddBox(enclosure, panelX, panelY, panelZ, panelW, panelH, panelD, 0.015f);
        float panelFront = panelZ + panelD * 0.5f;
        AddBox(set.Part("ControlScreen", EquipScreen), panelX, panelY + panelH * 0.13f, panelFront + d * 0.006f, panelW * 0.72f, panelH * 0.55f, d * 0.012f, 0.004f);
        var panelButtons = set.Part("PanelButtons", EquipSignal);
        foreach (float dx in new[] { -0.06f, -0.01f, 0.04f })
            AddBox(panelButtons, panelX + dx * w, panelY - panelH * 0.285f, panelFront + d * 0.006f, w * 0.032f, h * 0.026f, d * 0.012f, 0.004f);
        AddCylinder(set.Part("EStop", EquipStop), new Vector3D<float>(panelX + w * 0.075f, panelY - panelH * 0.285f, panelFront + d * 0.012f), w * 0.022f, d * 0.024f, CylinderAxis.Z, 18, 0.006f);

        // Stack light on the roof, coolant tank with filler cap on the lower left side.
        AddCylinder(hardware, new Vector3D<float>(-w * 0.34f, h * 0.955f, -d * 0.10f), w * 0.012f, h * 0.03f, CylinderAxis.Y, 12, 0.003f);
        AddCylinder(set.Part("Beacon", EquipSignal), new Vector3D<float>(-w * 0.34f, h * 0.982f, -d * 0.10f), w * 0.024f, h * 0.024f, CylinderAxis.Y, 16, 0.008f);
        AddCylinder(hardware, new Vector3D<float>(-w * 0.45f, h * 0.1525f, -d * 0.10f), w * 0.03f, h * 0.025f, CylinderAxis.Y, 16, 0.006f);
        AddBox(set.Part("CoolantTank", EquipCoolant), -w * 0.45f, h * 0.07f, -d * 0.10f, w * 0.09f, h * 0.14f, d * 0.40f, 0.02f);
        return set.Build();
    }

    /// <summary>Ultrasonic washer: cabinet + tank with liquid, hinged lid propped open, basket with handle, control box with screen.</summary>
    private static List<EquipmentMeshPart> BuildUltrasonicWasherParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        float plinthH = h * 0.09f, cabTop = h * 0.48f, cabW = w * 0.86f, cabD = d * 0.78f;

        AddBox(set.Part("Base", EquipBase), 0f, plinthH * 0.5f, 0f, w * 0.90f, plinthH, d * 0.82f, 0.02f);
        AddBox(set.Part("Cabinet", body), 0f, (plinthH + cabTop) * 0.5f, 0f, cabW, cabTop - plinthH, cabD, 0.03f);

        float rimH = h * 0.04f, rimTop = cabTop + rimH;
        var rim = set.Part("TankRim", EquipSteel);
        AddBox(rim, 0f, cabTop + rimH * 0.5f, 0f, w * 0.82f, rimH, d * 0.74f, 0.012f);
        AddBox(set.Part("Liquid", EquipLiquid), 0f, rimTop - h * 0.004f, 0f, w * 0.74f, h * 0.016f, d * 0.66f, 0.004f);

        // Lid hinged at the back edge, propped open at 38 degrees so the liquid and basket handle stay visible.
        float hingeY = rimTop + h * 0.005f, hingeZ = -d * 0.365f;
        float lidW = w * 0.84f, lidT = h * 0.035f, lidD = d * 0.62f;
        float lidAngle = -38f * MathF.PI / 180f;
        var lidXf = Matrix4X4.CreateRotationX(lidAngle) * Matrix4X4.CreateTranslation(new Vector3D<float>(0f, hingeY, hingeZ));
        float lidCenterZ = d * 0.005f + lidD * 0.5f;
        var lid = set.Part("Lid", body);
        AddBox(lid, 0f, 0f, lidCenterZ, lidW, lidT, lidD, 0.02f, lidXf);
        AddBox(lid, 0f, lidT * 0.5f + h * 0.010f, lidCenterZ, lidW * 0.70f, h * 0.020f, lidD * 0.68f, 0.012f, lidXf);

        foreach (float sx in new[] { -1f, 1f })
        {
            AddBox(rim, sx * w * 0.28f, hingeY, hingeZ + d * 0.005f, w * 0.06f, h * 0.035f, d * 0.035f, 0.008f);
            var lower = new Vector3D<float>(sx * w * 0.30f, rimTop - h * 0.01f, hingeZ + d * 0.02f);
            var upper = Vector3D.Transform(new Vector3D<float>(sx * w * 0.30f, -lidT * 0.5f, d * 0.30f), lidXf);
            rim.AddBar(lower, upper, w * 0.018f, h * 0.018f, 0.004f);
        }
        AddBox(rim, 0f, lidT * 0.5f + h * 0.035f, lidCenterZ + lidD * 0.36f, w * 0.22f, h * 0.025f, d * 0.035f, 0.008f, lidXf);

        // Removable basket: rim frame and an arched handle rising above the tank.
        var basket = set.Part("Basket", EquipSteel);
        float basketY = rimTop + h * 0.012f;
        foreach (float sz in new[] { -1f, 1f })
            AddBox(basket, 0f, basketY, sz * d * 0.13f, w * 0.50f, h * 0.014f, d * 0.016f, 0.004f);
        foreach (float sx in new[] { -1f, 1f })
            AddBox(basket, sx * w * 0.25f, basketY, 0f, w * 0.016f, h * 0.014f, d * 0.276f, 0.004f);
        var handle = new List<Vector3D<float>>
        {
            new(-w * 0.25f, basketY, 0f),
            new(-w * 0.25f, h * 0.64f, 0f),
            new(-w * 0.18f, h * 0.675f, 0f),
            new(0f, h * 0.69f, 0f),
            new(w * 0.18f, h * 0.675f, 0f),
            new(w * 0.25f, h * 0.64f, 0f),
            new(w * 0.25f, basketY, 0f)
        };
        basket.AddTubePath(handle, h * 0.016f, 8, true);

        // Control box mounted on the front right with a screen and two buttons.
        float cbX = w * 0.26f, cbY = h * 0.32f, cbW = w * 0.24f, cbH = h * 0.18f, cbD = d * 0.08f, cbZ = cabD * 0.5f + d * 0.025f;
        AddBox(set.Part("ControlBox", body), cbX, cbY, cbZ, cbW, cbH, cbD, 0.015f);
        float cbFront = cbZ + cbD * 0.5f;
        AddBox(set.Part("Screen", EquipScreen), cbX - w * 0.035f, cbY + h * 0.02f, cbFront + d * 0.005f, cbW * 0.54f, cbH * 0.42f, d * 0.010f, 0.004f);
        var buttons = set.Part("Buttons", EquipSignal);
        foreach (float dx in new[] { 0.045f, 0.10f })
            AddBox(buttons, cbX + dx * w, cbY - h * 0.02f, cbFront + d * 0.006f, w * 0.032f, h * 0.03f, d * 0.012f, 0.004f);
        return set.Build();
    }

    /// <summary>Laser marker: cabinet base, back column with carriage and laser head + lens/beam, work table with workpiece, half-open framed safety window and control panel.</summary>
    private static List<EquipmentMeshPart> BuildLaserMarkerParts(Vector3D<float> env, string category)
    {
        float w = env.X, h = env.Y, d = env.Z;
        var set = new EquipPartSet();
        var body = EquipBody(category);
        float plinthH = h * 0.05f, cabTop = h * 0.43f, cabW = w * 0.90f, cabD = d * 0.86f, zc = -d * 0.03f;
        float cabFront = zc + cabD * 0.5f, colX = w * 0.13f, colZ = -d * 0.30f;

        AddBox(set.Part("Base", EquipBase), 0f, plinthH * 0.5f, zc, w * 0.93f, plinthH, d * 0.89f, 0.012f);
        AddBox(set.Part("Cabinet", body), 0f, (plinthH + cabTop) * 0.5f, zc, cabW, cabTop - plinthH, cabD, 0.03f);

        // Work table with locating pins and a workpiece under the laser head.
        float tableTop = cabTop + h * 0.025f, wpZ = d * 0.08f;
        var table = set.Part("Table", EquipSteel);
        AddBox(table, colX, cabTop + h * 0.0125f, wpZ, w * 0.50f, h * 0.025f, d * 0.46f, 0.012f);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                AddCylinder(table, new Vector3D<float>(colX + sx * w * 0.10f, tableTop + h * 0.009f, wpZ + sz * d * 0.09f), w * 0.012f, h * 0.018f, CylinderAxis.Y, 12, 0.003f);
        AddBox(set.Part("Workpiece", EquipChrome), colX, tableTop + h * 0.011f, wpZ, w * 0.16f, h * 0.022f, d * 0.16f, 0.008f);

        // Column, cap, carriage, safety-window frame (posts + top beam + half-open front shield frame).
        AddBox(set.Part("Column", body), colX, h * 0.69f, colZ, w * 0.16f, h * 0.52f, d * 0.14f, 0.02f);
        var frame = set.Part("Frame", EquipBase);
        AddBox(frame, colX, h * 0.9625f, colZ, w * 0.20f, h * 0.025f, d * 0.18f, 0.008f);
        float headY = h * 0.78f, headZ = -d * 0.01f;
        AddBox(frame, colX, headY, colZ + d * 0.14f, w * 0.20f, h * 0.11f, d * 0.14f, 0.012f);
        float shieldZ = d * 0.36f;
        foreach (float sx in new[] { -1f, 1f })
            AddBox(frame, sx * w * 0.45f, h * 0.665f, shieldZ, w * 0.035f, h * 0.47f, d * 0.05f, 0.008f);
        AddBox(frame, 0f, h * 0.9175f, shieldZ, w * 0.935f, h * 0.035f, d * 0.05f, 0.008f);
        AddBox(frame, -w * 0.25f, h * 0.65f, shieldZ + d * 0.01f, w * 0.42f, h * 0.44f, d * 0.03f, 0.012f);
        AddBox(set.Part("Window", EquipGlass), -w * 0.25f, h * 0.65f, shieldZ + d * 0.032f, w * 0.34f, h * 0.36f, d * 0.014f, 0.006f);

        // Laser head housing on the carriage, lens barrel, glowing lens and beam down to the workpiece.
        var head = set.Part("LaserHead", body);
        AddBox(head, colX, headY, headZ, w * 0.24f, h * 0.14f, d * 0.26f, 0.025f);
        AddBox(head, colX, h * 0.8625f, headZ, w * 0.16f, h * 0.025f, d * 0.18f, 0.008f);
        AddCylinder(set.Part("Lens", EquipSteel), new Vector3D<float>(colX, h * 0.675f, wpZ), w * 0.045f, h * 0.07f, CylinderAxis.Y, 24, 0.01f);
        AddCylinder(set.Part("LensGlass", EquipLaser), new Vector3D<float>(colX, h * 0.6275f, wpZ), w * 0.032f, h * 0.025f, CylinderAxis.Y, 20, 0.006f);
        float beamBottom = tableTop + h * 0.022f, beamTop = h * 0.615f;
        if (beamTop > beamBottom)
            AddCylinder(set.Part("LaserBeam", EquipLaser), new Vector3D<float>(colX, (beamTop + beamBottom) * 0.5f, wpZ), w * 0.005f, beamTop - beamBottom, CylinderAxis.Y, 8, 0f);

        // Control panel on the front right with screen/buttons and a status light on the top beam.
        float panelX = w * 0.29f, panelY = h * 0.36f, panelW = w * 0.22f, panelH = h * 0.14f, panelD = d * 0.07f, panelZ = cabFront + d * 0.015f;
        AddBox(set.Part("ControlPanel", body), panelX, panelY, panelZ, panelW, panelH, panelD, 0.015f);
        float panelFront = panelZ + panelD * 0.5f;
        AddBox(set.Part("Screen", EquipScreen), panelX, panelY + h * 0.015f, panelFront + d * 0.006f, panelW * 0.64f, panelH * 0.50f, d * 0.012f, 0.004f);
        var buttons = set.Part("Buttons", EquipSignal);
        foreach (float dx in new[] { -0.04f, 0.04f })
            AddBox(buttons, panelX + dx * w, panelY - h * 0.045f, panelFront + d * 0.006f, w * 0.03f, h * 0.025f, d * 0.012f, 0.004f);
        AddCylinder(set.Part("StatusLight", EquipSignal), new Vector3D<float>(w * 0.34f, h * 0.948f, shieldZ), w * 0.022f, h * 0.026f, CylinderAxis.Y, 16, 0.006f);
        return set.Build();
    }

    // ---------- geometry helpers ----------

    private sealed record RawPiece(string Name, MeshData Mesh, EquipmentMaterialSpec Material, Matrix4X4<float> World);

    private static void CollectSubtree(SceneObjectViewModel vm, Matrix4X4<float> parentWorld, List<RawPiece> output)
    {
        var obj = vm.SceneObject;
        var world = obj.Transform.LocalMatrix * parentWorld;
        var mesh = obj.MeshBlueprint;
        if (mesh != null && mesh.Vertices.Length > 0 && mesh.Indices.Length > 0)
            output.Add(new RawPiece(obj.Name, mesh, EquipmentMaterialSpec.FromMaterial(obj.Material, obj.Name), world));
        foreach (var child in vm.Children)
            CollectSubtree(child, world, output);
    }

    /// <summary>Fit every piece into the model envelope and merge pieces that share a material.</summary>
    private static List<EquipmentMeshPart>? NormalizeAndMerge(List<RawPiece> pieces, Vector3D<float> envelope)
    {
        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        bool any = false;
        foreach (var piece in pieces)
        {
            foreach (var v in piece.Mesh.Vertices)
            {
                var p = Vector3D.Transform(v.Position, piece.World);
                min.X = MathF.Min(min.X, p.X); min.Y = MathF.Min(min.Y, p.Y); min.Z = MathF.Min(min.Z, p.Z);
                max.X = MathF.Max(max.X, p.X); max.Y = MathF.Max(max.Y, p.Y); max.Z = MathF.Max(max.Z, p.Z);
                any = true;
            }
        }
        if (!any) return null;

        var size = max - min;
        float sx = size.X > 1e-5f ? envelope.X / size.X : 1f;
        float sy = size.Y > 1e-5f ? envelope.Y / size.Y : 1f;
        float sz = size.Z > 1e-5f ? envelope.Z / size.Z : 1f;
        var center = (min + max) * 0.5f;
        // Envelope-local space: bottom at Y = 0, X/Z centred on the footprint centre.
        var fit = Matrix4X4.CreateScale(sx, sy, sz) *
                  Matrix4X4.CreateTranslation(-center.X * sx, -min.Y * sy, -center.Z * sz);

        var groups = new List<(EquipmentMaterialSpec Material, string Name, MeshAccumulator Accumulator)>();
        foreach (var piece in pieces)
        {
            int index = groups.FindIndex(g => MaterialsEqual(g.Material, piece.Material));
            if (index < 0)
            {
                groups.Add((piece.Material, piece.Name, new MeshAccumulator()));
                index = groups.Count - 1;
            }
            var group = groups[index];
            group.Accumulator.Append(piece.Mesh, piece.World * fit);
        }

        var result = new List<EquipmentMeshPart>(groups.Count);
        foreach (var group in groups)
        {
            var mesh = group.Accumulator.Build();
            if (mesh.Indices.Length == 0) continue;
            result.Add(new EquipmentMeshPart(group.Name, mesh, Vector3D<float>.Zero, group.Material));
        }
        return result;
    }

    private static bool MaterialsEqual(EquipmentMaterialSpec a, EquipmentMaterialSpec b)
        => string.Equals(a.Name, b.Name, StringComparison.Ordinal)
           && a.Albedo == b.Albedo
           && a.Metallic == b.Metallic
           && a.Roughness == b.Roughness
           && a.Detail == b.Detail
           && a.DetailScale == b.DetailScale
           && a.Emissive == b.Emissive
           && a.EmissiveIntensity == b.EmissiveIntensity;

    private static MeshData BoxMesh(float x, float y, float z, float bevel)
    {
        var mb = new MeshBuilder();
        mb.AddBox(Vector3D<float>.Zero, new Vector3D<float>(x, y, z), bevel);
        return mb.Build();
    }

    /// <summary>Concatenates transformed copies of meshes into one geometry buffer.</summary>
    private sealed class MeshAccumulator
    {
        private readonly List<Vertex> _vertices = new();
        private readonly List<uint> _indices = new();

        public void Append(MeshData mesh, Matrix4X4<float> transform)
        {
            if (mesh.Vertices.Length == 0 || mesh.Indices.Length == 0) return;
            bool identity = transform == Matrix4X4<float>.Identity;
            var normalMatrix = identity ? Matrix4X4<float>.Identity : Matrix4X4.Transpose(Matrix4X4.Invert(transform, out var inv) ? inv : transform);
            uint baseVertex = (uint)_vertices.Count;
            foreach (var v in mesh.Vertices)
            {
                if (identity)
                {
                    _vertices.Add(v);
                    continue;
                }
                var position = Vector3D.Transform(v.Position, transform);
                var normal = NormalizeOr(Vector3D.TransformNormal(v.Normal, normalMatrix), v.Normal, out bool nOk);
                var tangent = NormalizeOr(Vector3D.TransformNormal(v.Tangent, transform), v.Tangent, out _);
                var bitangent = NormalizeOr(Vector3D.TransformNormal(v.Bitangent, transform), v.Bitangent, out _);
                _vertices.Add(new Vertex(position, nOk ? normal : Vector3D<float>.UnitY, tangent, bitangent, v.Color, v.TexCoord));
            }
            foreach (uint i in mesh.Indices)
                _indices.Add(baseVertex + i);
        }

        public MeshData Build() => new(_vertices.ToArray(), _indices.ToArray());

        private static Vector3D<float> NormalizeOr(Vector3D<float> value, Vector3D<float> fallback, out bool ok)
        {
            float len = MathF.Sqrt(value.X * value.X + value.Y * value.Y + value.Z * value.Z);
            if (len > 1e-6f)
            {
                ok = true;
                return value * (1f / len);
            }
            ok = false;
            return fallback;
        }
    }
}
