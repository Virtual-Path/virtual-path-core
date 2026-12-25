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
    /// <summary>A real procedural mesh derived from a <c>builtin:part/...</c> or <c>builtin:scene/...</c> source.</summary>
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
/// <item><c>builtin:part/&lt;partId&gt;</c> uses <see cref="PartsLibrary"/> geometry; the <c>roller</c> part is
///   turned into a multi-roller conveyor bed with frame and legs built from the real roller mesh;</item>
/// <item><c>builtin:placeholder/...</c> keeps a box but improves it with a bevelled cabinet, plinth, cap and
///   category-coloured band; unknown sources / ids fall back to the plain envelope box.</item>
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
