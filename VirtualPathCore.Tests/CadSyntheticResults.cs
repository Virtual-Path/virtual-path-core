using System;
using System.Collections.Generic;
using System.IO;
using VirtualPathCore.Models.Cad;

namespace VirtualPathCore.Tests;

/// <summary>Synthetic <see cref="CadImportResult"/> builders for UI-free wizard / matcher / alignment tests (no sidecar or disk I/O).</summary>
internal static class CadSynthetic
{
    public const string SampleSha = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    public const string SampleMetadataPath = @"C:\vp-test\cache\sample\auto-d1\metadata.json";
    public const string SampleGlbPath = @"C:\vp-test\cache\sample\auto-d1\model.glb";

    public static CadImportResult Dxf(
        string inputPath,
        IReadOnlyList<(string BlockName, CadVec3 Position, double RotationDeg, Dictionary<string, string>? Attributes)> blocks,
        int triangles = 120,
        int vertices = 180,
        IReadOnlyList<string>? warnings = null,
        string layer = "EQUIPMENT",
        bool fromCache = false,
        CadBoundingBox? bbox = null)
    {
        var placeholders = new List<CadBlockPlaceholder>();
        var root = new CadNode
        {
            Id = "root",
            Name = Path.GetFileNameWithoutExtension(inputPath),
            Kind = CadNodeKinds.Root,
            SourceId = "dxf:root",
            ClassName = "DXF"
        };

        int index = 0;
        foreach (var block in blocks)
        {
            string handle = "H" + (100 + index).ToString();
            string nodeId = "insert:" + handle;
            var attributes = block.Attributes != null
                ? new Dictionary<string, string>(block.Attributes, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            var insert = new CadBlockInsert
            {
                BlockName = block.BlockName,
                Layer = layer,
                Handle = handle,
                Position = block.Position,
                RotationDeg = block.RotationDeg,
                Scale = new CadVec3(1, 1, 1),
                Attributes = attributes
            };
            placeholders.Add(new CadBlockPlaceholder
            {
                NodeId = nodeId,
                BlockName = insert.BlockName,
                Layer = insert.Layer,
                Handle = handle,
                Position = insert.Position,
                RotationDeg = insert.RotationDeg,
                Scale = insert.Scale,
                Attributes = new Dictionary<string, string>(attributes, StringComparer.Ordinal)
            });
            root.Children.Add(new CadNode
            {
                Id = nodeId,
                Name = block.BlockName,
                Kind = CadNodeKinds.Placeholder,
                SourceId = nodeId,
                ClassName = "INSERT",
                Layer = layer,
                Insert = insert,
                BoundingBox = new CadBoundingBox
                {
                    Min = new CadVec3(block.Position.X - 500, block.Position.Y, block.Position.Z - 500),
                    Max = new CadVec3(block.Position.X + 500, block.Position.Y + 1800, block.Position.Z + 500)
                }
            });
            index++;
        }

        var layers = new List<CadLayerInfo>
        {
            new() { Name = layer, Color = "#00ff00", Visible = true, EntityCount = blocks.Count, TriangleCount = 0 },
            new() { Name = "WALLS", Color = "#ffffff", Visible = true, EntityCount = 4, TriangleCount = triangles }
        };
        var bounds = bbox ?? new CadBoundingBox { Min = new CadVec3(0, 0, -5000), Max = new CadVec3(10000, 0, 5000) };
        return Build("dxf", inputPath, root, placeholders, layers, triangles, vertices, warnings, fromCache, bounds, 1 + root.Children.Count);
    }

    public static CadImportResult Ifc(
        string inputPath,
        IReadOnlyList<(string Name, string ClassName, CadVec3 Min, CadVec3 Max)> components,
        int triangles = 200,
        IReadOnlyList<string>? warnings = null)
    {
        var root = new CadNode
        {
            Id = "root",
            Name = Path.GetFileNameWithoutExtension(inputPath),
            Kind = CadNodeKinds.Root,
            SourceId = "ifc:project",
            ClassName = "IFC"
        };
        var storey = new CadNode
        {
            Id = "storey:1",
            Name = "Storey 1",
            Kind = CadNodeKinds.Storey,
            SourceId = "IfcBuildingStorey#1",
            ClassName = "IfcBuildingStorey"
        };
        root.Children.Add(storey);
        int index = 0;
        foreach (var component in components)
        {
            storey.Children.Add(new CadNode
            {
                Id = "prod:" + index,
                Name = component.Name,
                Kind = CadNodeKinds.Component,
                SourceId = "IfcProduct#" + index,
                ClassName = component.ClassName,
                BoundingBox = new CadBoundingBox { Min = component.Min, Max = component.Max },
                TriangleCount = 10,
                VertexCount = 12
            });
            index++;
        }
        var bbox = new CadBoundingBox { Min = new CadVec3(0, 0, 0), Max = new CadVec3(4000, 2000, 4000) };
        return Build("ifc", inputPath, root, new List<CadBlockPlaceholder>(), new List<CadLayerInfo>(), triangles, triangles, warnings, false, bbox, 2 + components.Count);
    }

    private static CadImportResult Build(
        string format,
        string inputPath,
        CadNode root,
        List<CadBlockPlaceholder> placeholders,
        List<CadLayerInfo> layers,
        int triangles,
        int vertices,
        IReadOnlyList<string>? warnings,
        bool fromCache,
        CadBoundingBox bbox,
        int nodeCount)
    {
        var metadata = new CadMetadata
        {
            SchemaVersion = "1.0",
            Generator = "cad-test 1.0",
            Source = new CadSourceInfo
            {
                Path = inputPath,
                FileName = Path.GetFileName(inputPath),
                Format = format,
                SizeBytes = 42,
                Sha256 = SampleSha
            },
            SourceUnits = "mm",
            SourceUnitScaleToMm = 1.0,
            ConvertedUnits = "mm",
            UpAxis = "Y",
            Handedness = "right",
            Deflection = 1.0,
            Glb = new CadGlbInfo
            {
                Path = "model.glb",
                SizeBytes = 16,
                TriangleCount = triangles,
                VertexCount = vertices,
                NodeCount = nodeCount,
                MaterialCount = 1
            },
            Statistics = new CadStatistics
            {
                Nodes = nodeCount,
                Meshes = 1,
                Triangles = triangles,
                Vertices = vertices,
                Layers = layers.Count,
                Inserts = placeholders.Count,
                Entities = placeholders.Count,
                SkippedEntities = 0
            },
            BoundingBox = bbox,
            Tree = new List<CadNode> { root },
            BlockPlaceholders = placeholders,
            Layers = layers,
            Warnings = warnings != null ? new List<string>(warnings) : new List<string>()
        };

        return new CadImportResult
        {
            InputPath = inputPath,
            OutputDirectory = @"C:\vp-test\cache\sample\auto-d1",
            GlbPath = SampleGlbPath,
            MetadataPath = SampleMetadataPath,
            Metadata = metadata,
            FromCache = fromCache
        };
    }
}
