using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Cad;

/// <summary>
/// The <c>metadata.json</c> document written next to <c>model.glb</c> by the Python CAD sidecar
/// (<c>tools/cad-convert</c>). Units are millimetres, axes Y-up right-handed (glTF convention).
/// </summary>
public sealed class CadMetadata
{
    public string SchemaVersion { get; set; } = "1.0";
    public string Generator { get; set; } = "";
    public CadSourceInfo Source { get; set; } = new();
    public string SourceUnits { get; set; } = "mm";
    public double SourceUnitScaleToMm { get; set; } = 1.0;
    public string ConvertedUnits { get; set; } = "mm";
    public string UpAxis { get; set; } = "Y";
    public string Handedness { get; set; } = "right";
    public double Deflection { get; set; } = 1.0;
    public CadGlbInfo Glb { get; set; } = new();
    public CadStatistics Statistics { get; set; } = new();

    /// <summary>Overall bounding box in millimetres (Y-up), or null when the model has no geometry.</summary>
    [JsonPropertyName("bbox")]
    public CadBoundingBox? BoundingBox { get; set; }

    /// <summary>Structure tree (single root for DXF / STEP / IFC conversions).</summary>
    public List<CadNode> Tree { get; set; } = new();

    /// <summary>DXF block INSERTs in document order (empty for STEP / IFC).</summary>
    public List<CadBlockPlaceholder> BlockPlaceholders { get; set; } = new();

    /// <summary>DXF layer table summary (empty for STEP / IFC).</summary>
    public List<CadLayerInfo> Layers { get; set; } = new();

    public List<string> Warnings { get; set; } = new();

    /// <summary>Depth-first enumeration of every node in <see cref="Tree"/>.</summary>
    public IEnumerable<CadNode> EnumerateNodes()
    {
        foreach (CadNode root in Tree ?? new List<CadNode>())
        {
            foreach (CadNode node in root.Traverse())
                yield return node;
        }
    }
}

/// <summary>Source file identity recorded by the sidecar.</summary>
public sealed class CadSourceInfo
{
    public string Path { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Format { get; set; } = "";
    public long SizeBytes { get; set; }

    /// <summary>Lowercase SHA-256 hex of the input file bytes.</summary>
    public string Sha256 { get; set; } = "";
}

/// <summary>Summary of the generated <c>model.glb</c>.</summary>
public sealed class CadGlbInfo
{
    public string Path { get; set; } = "model.glb";
    public long SizeBytes { get; set; }
    public int TriangleCount { get; set; }
    public int VertexCount { get; set; }
    public int NodeCount { get; set; }
    public int MaterialCount { get; set; }
}

/// <summary>Conversion statistics (triangles / vertices are totals across the whole model).</summary>
public sealed class CadStatistics
{
    public int Nodes { get; set; }
    public int Meshes { get; set; }
    public int Triangles { get; set; }
    public int Vertices { get; set; }
    public int Layers { get; set; }
    public int Inserts { get; set; }
    public int Entities { get; set; }
    public int SkippedEntities { get; set; }
}

/// <summary>Axis-aligned bounding box in millimetres (Y-up).</summary>
public sealed class CadBoundingBox
{
    public CadVec3 Min { get; set; }
    public CadVec3 Max { get; set; }

    public CadVec3 Size => new(Max.X - Min.X, Max.Y - Min.Y, Max.Z - Min.Z);

    public bool IsFinite => Min.IsFinite && Max.IsFinite;

    /// <summary>True when every Min component is less than or equal to the matching Max component (1e-6 tolerance).</summary>
    public bool IsOrdered(double tolerance = 1e-6)
        => Min.X <= Max.X + tolerance && Min.Y <= Max.Y + tolerance && Min.Z <= Max.Z + tolerance;
}

/// <summary>One DXF layer table entry as recorded in metadata.</summary>
public sealed class CadLayerInfo
{
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#b4bcc8";
    public bool Visible { get; set; } = true;
    public int EntityCount { get; set; }
    public int TriangleCount { get; set; }
}
