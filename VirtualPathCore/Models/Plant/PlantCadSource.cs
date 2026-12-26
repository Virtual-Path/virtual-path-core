using System;
using System.IO;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services.Cad;

namespace VirtualPathCore.Models.Plant;

/// <summary>
/// Optional provenance record of the last CAD file imported into a <see cref="PlantLayout"/> (stored as
/// <c>cadSource</c> in standalone plant JSON and as <c>CadSource</c> inside a <c>.vpproj</c> project).
/// The GLB mesh itself is not rendered in the plant viewport yet; this record keeps the conversion
/// identity, cache paths and statistics so the import can be audited or re-aligned later.
/// </summary>
public sealed class PlantCadSource
{
    /// <summary>Absolute path of the original CAD file.</summary>
    public string InputPath { get; set; } = "";

    /// <summary>File name of the original CAD file.</summary>
    public string FileName { get; set; } = "";

    /// <summary>Resolved source format: <c>dxf</c>, <c>step</c> or <c>ifc</c>.</summary>
    public string Format { get; set; } = "";

    /// <summary>Tessellation / curve-flattening deflection in millimetres used for the conversion.</summary>
    public double Deflection { get; set; }

    /// <summary>Lowercase SHA-256 hex of the input file (conversion cache key).</summary>
    public string Sha256 { get; set; } = "";

    /// <summary>Absolute path of the converted <c>model.glb</c> (cache directory).</summary>
    public string GlbPath { get; set; } = "";

    /// <summary>Absolute path of the sidecar <c>metadata.json</c> (cache directory).</summary>
    public string MetadataPath { get; set; } = "";

    public int TriangleCount { get; set; }
    public int VertexCount { get; set; }
    public int NodeCount { get; set; }
    public int LayerCount { get; set; }
    public int PlaceholderCount { get; set; }
    public int WarningCount { get; set; }

    /// <summary>UTC timestamp of the import (null for hand-built records).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? ImportedAtUtc { get; set; }

    /// <summary>Build a provenance record from a completed CAD conversion.</summary>
    public static PlantCadSource FromResult(CadImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CadMetadata metadata = result.Metadata;
        return new PlantCadSource
        {
            InputPath = result.InputPath ?? "",
            FileName = string.IsNullOrWhiteSpace(metadata.Source.FileName) ? Path.GetFileName(result.InputPath ?? "") : metadata.Source.FileName,
            Format = metadata.Source.Format ?? "",
            Deflection = metadata.Deflection,
            Sha256 = metadata.Source.Sha256 ?? "",
            GlbPath = result.GlbPath ?? "",
            MetadataPath = result.MetadataPath ?? "",
            TriangleCount = result.TriangleCount,
            VertexCount = result.VertexCount,
            NodeCount = metadata.Statistics.Nodes > 0 ? metadata.Statistics.Nodes : CountNodes(result),
            LayerCount = (metadata.Layers?.Count ?? 0) > 0 ? metadata.Layers!.Count : metadata.Statistics.Layers,
            PlaceholderCount = CadPlacementCandidates.CountPlaceholders(result),
            WarningCount = metadata.Warnings?.Count ?? 0,
            ImportedAtUtc = DateTime.UtcNow
        };
    }

    public PlantCadSource Clone() => (PlantCadSource)MemberwiseClone();

    private static int CountNodes(CadImportResult result)
    {
        int count = 0;
        foreach (CadNode _ in result.EnumerateNodes())
            count++;
        return count;
    }
}
