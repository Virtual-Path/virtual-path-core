using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtualPathCore.Models.Cad;

/// <summary>
/// Result of a CAD import through <c>CadConversionService</c>: the generated GLB, its metadata
/// and the cache location. <see cref="GlbPath"/> and <see cref="MetadataPath"/> are absolute and
/// stay valid after the call returns (cached entries live under the configured cache directory).
/// </summary>
public sealed class CadImportResult
{
    /// <summary>Absolute path of the original input file.</summary>
    public required string InputPath { get; init; }

    /// <summary>Absolute directory that holds <see cref="GlbPath"/> and <see cref="MetadataPath"/>.</summary>
    public required string OutputDirectory { get; init; }

    /// <summary>Absolute path of the converted GLB (millimetres, Y-up, right-handed).</summary>
    public required string GlbPath { get; init; }

    /// <summary>Absolute path of <c>metadata.json</c>.</summary>
    public required string MetadataPath { get; init; }

    public required CadMetadata Metadata { get; init; }

    /// <summary>True when the result came from the conversion cache without invoking the sidecar.</summary>
    public bool FromCache { get; init; }

    /// <summary>Wall-clock conversion time; null on cache hits.</summary>
    public TimeSpan? ConversionTime { get; init; }

    /// <summary>Resolved source format: <c>dxf</c>, <c>step</c> or <c>ifc</c>.</summary>
    public string Format => Metadata.Source.Format;

    public IReadOnlyList<CadNode> Tree => Metadata.Tree;

    public IReadOnlyList<CadBlockPlaceholder> BlockPlaceholders => Metadata.BlockPlaceholders;

    public IReadOnlyList<CadLayerInfo> Layers => Metadata.Layers;

    public IReadOnlyList<string> Warnings => Metadata.Warnings;

    public int TriangleCount => Metadata.Statistics.Triangles;

    public int VertexCount => Metadata.Statistics.Vertices;

    /// <summary>Depth-first enumeration of every metadata node (root included).</summary>
    public IEnumerable<CadNode> EnumerateNodes() => Metadata.EnumerateNodes();

    public CadNode? FindNode(string id)
        => EnumerateNodes().FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));

    /// <summary>Flat list of placeholder nodes (<c>kind == "placeholder"</c>) in tree order.</summary>
    public IEnumerable<CadNode> EnumeratePlaceholderNodes()
        => EnumerateNodes().Where(n => string.Equals(n.Kind, CadNodeKinds.Placeholder, StringComparison.OrdinalIgnoreCase));
}
