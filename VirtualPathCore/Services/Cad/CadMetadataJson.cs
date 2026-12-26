using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Cad;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// Reader / validator for the sidecar's <c>metadata.json</c> (camelCase, tolerant of unknown
/// properties so newer sidecars can add fields without breaking older Core builds).
/// </summary>
public static class CadMetadataJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static JsonSerializerOptions CreateOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true
    };

    public static CadMetadata Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The CAD metadata JSON is empty.");
        if (json[0] == '\uFEFF')
            json = json.Substring(1);
        CadMetadata? metadata;
        try
        {
            metadata = JsonSerializer.Deserialize<CadMetadata>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The CAD metadata JSON is invalid: " + ex.Message, ex);
        }
        if (metadata == null)
            throw new InvalidDataException("The CAD metadata JSON is null.");
        Normalize(metadata);
        return metadata;
    }

    public static CadMetadata Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("CAD metadata file not found.", path);
        return Parse(File.ReadAllText(path, Encoding.UTF8));
    }

    public static string Serialize(CadMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        return JsonSerializer.Serialize(metadata, Options);
    }

    /// <summary>Fill null collections so callers never have to null-check nested lists.</summary>
    public static void Normalize(CadMetadata metadata)
    {
        metadata.Source ??= new CadSourceInfo();
        metadata.Glb ??= new CadGlbInfo();
        metadata.Statistics ??= new CadStatistics();
        metadata.Tree ??= new List<CadNode>();
        metadata.BlockPlaceholders ??= new List<CadBlockPlaceholder>();
        metadata.Layers ??= new List<CadLayerInfo>();
        metadata.Warnings ??= new List<string>();
        foreach (CadNode root in metadata.Tree)
            NormalizeNode(root);
        foreach (CadBlockPlaceholder placeholder in metadata.BlockPlaceholders)
        {
            placeholder.Attributes ??= new Dictionary<string, string>();
            if (placeholder.Layer == null) placeholder.Layer = "";
            if (placeholder.BlockName == null) placeholder.BlockName = "";
        }
        foreach (CadLayerInfo layer in metadata.Layers)
        {
            layer.Name ??= "";
            layer.Color ??= "";
        }
    }

    private static void NormalizeNode(CadNode node)
    {
        node.Id ??= "";
        node.Name ??= "";
        node.Kind ??= "";
        node.Children ??= new List<CadNode>();
        node.Annotations ??= new List<CadTextAnnotation>();
        if (node.Insert != null)
            node.Insert.Attributes ??= new Dictionary<string, string>();
        foreach (CadTextAnnotation annotation in node.Annotations)
        {
            annotation.Type ??= "";
            annotation.Text ??= "";
        }
        foreach (CadNode child in node.Children)
            NormalizeNode(child);
    }

    /// <summary>
    /// Semantic validation of parsed metadata. Returns an empty list for a valid document; each
    /// issue is a short human-readable sentence (path + problem).
    /// </summary>
    public static IReadOnlyList<string> Validate(CadMetadata? metadata)
    {
        var issues = new List<string>();
        if (metadata == null)
        {
            issues.Add("metadata is null.");
            return issues;
        }

        if (string.IsNullOrWhiteSpace(metadata.SchemaVersion))
            issues.Add("schemaVersion is missing.");
        else if (metadata.SchemaVersion.Split('.')[0] != "1")
            issues.Add($"schemaVersion '{metadata.SchemaVersion}' is not supported (expected 1.x).");

        if (!string.Equals(metadata.ConvertedUnits, "mm", StringComparison.OrdinalIgnoreCase))
            issues.Add($"convertedUnits must be 'mm' but was '{metadata.ConvertedUnits}'.");
        if (!string.Equals(metadata.UpAxis, "Y", StringComparison.OrdinalIgnoreCase))
            issues.Add($"upAxis must be 'Y' but was '{metadata.UpAxis}'.");
        if (metadata.Source == null || string.IsNullOrWhiteSpace(metadata.Source.Format))
        {
            issues.Add("source.format is missing.");
        }
        else
        {
            string format = metadata.Source.Format.Trim().ToLowerInvariant();
            if (format is not ("dxf" or "step" or "ifc"))
                issues.Add($"source.format must be dxf, step or ifc but was '{metadata.Source.Format}'.");
        }

        if (metadata.Glb == null || string.IsNullOrWhiteSpace(metadata.Glb.Path))
            issues.Add("glb.path is missing.");
        else if (!IsSafeRelativePath(metadata.Glb.Path))
            issues.Add($"glb.path '{metadata.Glb.Path}' must be a relative path inside the output directory.");
        if (metadata.Glb != null && metadata.Glb.TriangleCount < 0)
            issues.Add("glb.triangleCount must not be negative.");

        if (metadata.Statistics == null)
            issues.Add("statistics is missing.");
        else if (metadata.Statistics.Triangles < 0 || metadata.Statistics.Nodes < 0 || metadata.Statistics.Vertices < 0)
            issues.Add("statistics must not contain negative counts.");

        if (metadata.BoundingBox != null)
            ValidateBoundingBox(metadata.BoundingBox, "bbox", issues);

        if (metadata.Tree == null || metadata.Tree.Count == 0)
        {
            issues.Add("tree must contain at least one root node.");
        }
        else
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (CadNode root in metadata.Tree)
                ValidateNode(root, "tree", ids, issues);
        }

        if (metadata.BlockPlaceholders != null)
        {
            for (int i = 0; i < metadata.BlockPlaceholders.Count; i++)
            {
                CadBlockPlaceholder placeholder = metadata.BlockPlaceholders[i];
                string path = $"blockPlaceholders[{i}]";
                if (string.IsNullOrWhiteSpace(placeholder.NodeId))
                    issues.Add($"{path}.nodeId is missing.");
                if (string.IsNullOrWhiteSpace(placeholder.BlockName))
                    issues.Add($"{path}.blockName is missing.");
                if (!placeholder.Position.IsFinite)
                    issues.Add($"{path}.position contains a non-finite number.");
                if (!placeholder.Scale.IsFinite)
                    issues.Add($"{path}.scale contains a non-finite number.");
                if (!double.IsFinite(placeholder.RotationDeg))
                    issues.Add($"{path}.rotationDeg is not finite.");
            }
        }
        return issues;
    }

    private static void ValidateNode(CadNode node, string path, HashSet<string> ids, List<string> issues)
    {
        if (node == null)
        {
            issues.Add($"{path} is null.");
            return;
        }
        string label = string.IsNullOrWhiteSpace(node.Id) ? path : $"{path}('{node.Id}')";
        if (string.IsNullOrWhiteSpace(node.Id))
            issues.Add($"{path}.id is missing.");
        else if (!ids.Add(node.Id))
            issues.Add($"{path}: duplicate node id '{node.Id}'.");
        if (string.IsNullOrWhiteSpace(node.Name))
            issues.Add($"{label}.name is missing.");
        if (string.IsNullOrWhiteSpace(node.Kind))
            issues.Add($"{label}.kind is missing.");
        if (node.TriangleCount < 0)
            issues.Add($"{label}.triangleCount must not be negative.");
        if (node.BoundingBox != null)
            ValidateBoundingBox(node.BoundingBox, label + ".bbox", issues);
        if (string.Equals(node.Kind, CadNodeKinds.Placeholder, StringComparison.OrdinalIgnoreCase))
        {
            if (node.Insert == null)
                issues.Add($"{label}: placeholder node has no insert payload.");
            else if (string.IsNullOrWhiteSpace(node.Insert.BlockName))
                issues.Add($"{label}.insert.blockName is missing.");
        }
        if (node.Material != null && !double.IsFinite(node.Material.Opacity))
            issues.Add($"{label}.material.opacity is not finite.");
        foreach (CadNode child in node.Children ?? new List<CadNode>())
            ValidateNode(child, label + ".children", ids, issues);
    }

    private static void ValidateBoundingBox(CadBoundingBox box, string path, List<string> issues)
    {
        if (!box.IsFinite)
            issues.Add($"{path} contains a non-finite number.");
        else if (!box.IsOrdered())
            issues.Add($"{path}.min must be <= bbox.max on every axis.");
    }

    /// <summary>True for a non-empty relative path without drive letters, URIs or <c>..</c> segments.</summary>
    public static bool IsSafeRelativePath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            return false;
        string path = relativePath!.Replace('\\', '/');
        if (path.StartsWith("/", StringComparison.Ordinal) || path.Contains(':'))
            return false;
        if (Path.IsPathRooted(path))
            return false;
        foreach (string segment in path.Split('/'))
        {
            if (segment == "..")
                return false;
        }
        return true;
    }
}
