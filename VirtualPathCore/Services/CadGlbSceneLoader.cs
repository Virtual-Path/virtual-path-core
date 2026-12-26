using System;
using System.Collections.Generic;
using System.IO;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Outcome of loading a converted CAD <c>model.glb</c> as scene reference geometry.</summary>
public sealed record CadGlbSceneLoadResult
{
    public bool Loaded { get; init; }

    /// <summary>Error message when <see cref="Loaded"/> is false (missing file, invalid GLB, no meshes).</summary>
    public string? Error { get; init; }

    /// <summary>Resolved absolute path of the GLB that was (or should have been) loaded.</summary>
    public string? GlbPath { get; init; }

    public string SourceName { get; init; } = "";

    /// <summary>Generated wrapper root (tagged with <see cref="CadGlbSceneLoader.CadReferenceMarker"/>) or null.</summary>
    public SceneObjectViewModel? Root { get; init; }

    /// <summary>Every imported object that carries renderable geometry.</summary>
    public IReadOnlyList<SceneObjectViewModel> MeshObjects { get; init; } = Array.Empty<SceneObjectViewModel>();

    public int MeshObjectCount => MeshObjects.Count;
    public int TriangleCount { get; init; }
    public float UnitScale { get; init; } = CadGlbSceneLoader.DefaultUnitScale;
}

/// <summary>
/// Loads the <c>model.glb</c> produced by the CAD conversion pipeline (<see cref="CadImportResult.GlbPath"/> /
/// <see cref="PlantCadSource.GlbPath"/>) as non-persisted reference geometry using the existing glTF 2.0 importer
/// (<see cref="ModelImporterService"/>). The sidecar writes millimetres / Y-up / right-handed coordinates, so the
/// wrapper root scales the imported nodes by <see cref="DefaultUnitScale"/> (0.001 → scene metres) and lines the
/// drawing up with the plant layout (whose coordinates are millimetres converted the same way).
/// All failures (missing file, malformed GLB, empty mesh set) return <see cref="CadGlbSceneLoadResult.Loaded"/> = false
/// with an error string instead of throwing. The wrapper and its children are tagged
/// <see cref="CadReferenceMarker"/> so project saves filter them like other generated visuals and playback can keep
/// recolouring station objects independently.
/// </summary>
public static class CadGlbSceneLoader
{
    /// <summary>Custom property marking the generated CAD reference root (excluded from project saves).</summary>
    public const string CadReferenceMarker = "CadReference";

    /// <summary>Custom property holding the absolute GLB path the reference geometry was loaded from.</summary>
    public const string CadReferenceSourceProperty = "CadReferenceSource";

    /// <summary>Custom property on imported nodes: <c>root</c> or <c>geometry</c>.</summary>
    public const string CadReferenceRoleProperty = "CadReferenceRole";

    /// <summary>Millimetres → metres (the sidecar exports <c>convertedUnits = mm</c>).</summary>
    public const float DefaultUnitScale = 0.001f;

    public static bool IsCadReferenceObject(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(CadReferenceMarker) != null;

    public static bool IsCadReferenceObjectOrDescendant(SceneObjectViewModel? vm)
    {
        for (var current = vm; current != null; current = current.Parent)
        {
            if (IsCadReferenceObject(current)) return true;
        }
        return false;
    }

    /// <summary>Resolve the GLB path of a conversion result (absolute, relative to its output directory, or to the base directory).</summary>
    public static string? ResolveGlbPath(CadImportResult? result, string? baseDirectory = null)
        => result == null ? null : ResolveCandidate(result.GlbPath, result.OutputDirectory, baseDirectory);

    /// <summary>Resolve the GLB path stored in the plant CAD provenance record.</summary>
    public static string? ResolveGlbPath(PlantCadSource? source, string? baseDirectory = null)
    {
        if (source == null) return null;
        string? metadataDirectory = string.IsNullOrWhiteSpace(source.MetadataPath) ? null : Path.GetDirectoryName(source.MetadataPath);
        return ResolveCandidate(source.GlbPath, metadataDirectory, baseDirectory);
    }

    private static string? ResolveCandidate(string? glbPath, string? outputDirectory, string? baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(glbPath)) return null;
        var candidates = new List<string>();
        if (Path.IsPathRooted(glbPath))
        {
            candidates.Add(glbPath);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(outputDirectory)) candidates.Add(Path.Combine(outputDirectory!, glbPath));
            if (!string.IsNullOrWhiteSpace(baseDirectory)) candidates.Add(Path.Combine(baseDirectory!, glbPath));
            try { candidates.Add(Path.GetFullPath(glbPath)); } catch (Exception) { }
        }
        foreach (string candidate in candidates)
        {
            try
            {
                if (File.Exists(candidate)) return Path.GetFullPath(candidate);
            }
            catch (Exception)
            {
                // Malformed path characters: try the next candidate.
            }
        }
        return null;
    }

    /// <summary>Load the GLB referenced by a CAD conversion result. Never throws.</summary>
    public static CadGlbSceneLoadResult Load(CadImportResult? result, float unitScale = DefaultUnitScale, string? baseDirectory = null,
        Func<string, List<SceneObjectViewModel>>? importer = null, SceneService? sceneService = null)
    {
        if (result == null) return Failed("No CAD import result.", null, "", unitScale);
        string sourceName = Path.GetFileNameWithoutExtension(result.InputPath ?? "") is { Length: > 0 } name ? name : "CAD";
        string? resolved = ResolveGlbPath(result, baseDirectory);
        if (resolved == null)
            return Failed($"CAD reference GLB not found: {result.GlbPath}", result.GlbPath, sourceName, unitScale);
        return LoadFile(resolved, sourceName, unitScale, importer, sceneService);
    }

    /// <summary>Load the GLB referenced by the plant's persisted CAD provenance record. Never throws.</summary>
    public static CadGlbSceneLoadResult Load(PlantCadSource? source, string? baseDirectory = null, float unitScale = DefaultUnitScale,
        Func<string, List<SceneObjectViewModel>>? importer = null, SceneService? sceneService = null)
    {
        if (source == null) return Failed("No CAD source recorded.", null, "", unitScale);
        string sourceName = !string.IsNullOrWhiteSpace(source.FileName)
            ? Path.GetFileNameWithoutExtension(source.FileName)
            : "CAD";
        string? resolved = ResolveGlbPath(source, baseDirectory);
        if (resolved == null)
            return Failed($"CAD reference GLB not found: {source.GlbPath}", source.GlbPath, sourceName, unitScale);
        return LoadFile(resolved, sourceName, unitScale, importer, sceneService);
    }

    /// <summary>Load a GLB/GLTF file directly as CAD reference geometry. Never throws.</summary>
    public static CadGlbSceneLoadResult LoadGlb(string? glbPath, string? sourceName = null, float unitScale = DefaultUnitScale,
        Func<string, List<SceneObjectViewModel>>? importer = null, SceneService? sceneService = null)
    {
        if (string.IsNullOrWhiteSpace(glbPath) || !File.Exists(glbPath))
            return Failed($"CAD reference GLB not found: {glbPath}", glbPath, sourceName ?? "", unitScale);
        string fullPath;
        try { fullPath = Path.GetFullPath(glbPath); }
        catch (Exception) { fullPath = glbPath; }
        string name = string.IsNullOrWhiteSpace(sourceName)
            ? Path.GetFileNameWithoutExtension(fullPath)
            : sourceName!;
        return LoadFile(fullPath, name, unitScale, importer, sceneService);
    }

    private static CadGlbSceneLoadResult LoadFile(string fullPath, string sourceName, float unitScale,
        Func<string, List<SceneObjectViewModel>>? importer, SceneService? sceneService)
    {
        try
        {
            importer ??= path => new ModelImporterService().ImportModel(path, sceneService ?? new SceneService());
            List<SceneObjectViewModel> imported = importer(fullPath);
            if (imported == null || imported.Count == 0)
                return Failed("The CAD reference GLB contains no renderable meshes.", fullPath, sourceName, unitScale);

            var rootObject = new SceneObject
            {
                Name = LocalizationText.Format("CadReferenceRootName", "CAD Reference · {0}", sourceName)
            };
            rootObject.SetCustomProperty(CadReferenceMarker, "1");
            rootObject.SetCustomProperty(CadReferenceSourceProperty, fullPath);
            rootObject.SetCustomProperty(CadReferenceRoleProperty, "root");
            if (MathF.Abs(unitScale - 1f) > 1e-6f && float.IsFinite(unitScale) && unitScale > 0f)
                rootObject.Transform.Scale = new Vector3D<float>(unitScale, unitScale, unitScale);
            var root = new SceneObjectViewModel(rootObject);

            var meshes = new List<SceneObjectViewModel>();
            int triangles = 0;
            foreach (var child in imported)
            {
                if (child == null) continue;
                root.AddChildViewModel(child);
                CollectMeshObjects(child, meshes, ref triangles);
            }

            if (meshes.Count == 0)
                return Failed("The CAD reference GLB contains no mesh geometry.", fullPath, sourceName, unitScale);
            foreach (var mesh in meshes)
                mesh.SceneObject.SetCustomProperty(CadReferenceRoleProperty, "geometry");

            return new CadGlbSceneLoadResult
            {
                Loaded = true,
                GlbPath = fullPath,
                SourceName = sourceName,
                Root = root,
                MeshObjects = meshes,
                TriangleCount = triangles,
                UnitScale = unitScale
            };
        }
        catch (Exception ex)
        {
            return Failed(ex.Message, fullPath, sourceName, unitScale);
        }
    }

    private static void CollectMeshObjects(SceneObjectViewModel vm, List<SceneObjectViewModel> meshes, ref int triangles)
    {
        var mesh = vm.SceneObject.MeshBlueprint;
        if (mesh != null && mesh.Vertices.Length > 0 && mesh.Indices.Length >= 3)
        {
            meshes.Add(vm);
            triangles += mesh.Indices.Length / 3;
        }
        foreach (var child in vm.Children)
            CollectMeshObjects(child, meshes, ref triangles);
    }

    private static CadGlbSceneLoadResult Failed(string error, string? glbPath, string sourceName, float unitScale) => new()
    {
        Loaded = false,
        Error = error,
        GlbPath = glbPath,
        SourceName = sourceName,
        UnitScale = unitScale
    };

    /// <summary>Show or hide a reference subtree (the renderer checks each object's Active flag, so walk the tree).</summary>
    public static void SetSubtreeActive(SceneObjectViewModel? root, bool active)
    {
        if (root == null) return;
        root.SceneObject.Active = active;
        foreach (var child in root.Children)
            SetSubtreeActive(child, active);
    }
}
