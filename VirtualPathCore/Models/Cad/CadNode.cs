using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Cad;

/// <summary>Node kinds emitted by the CAD sidecar.</summary>
public static class CadNodeKinds
{
    public const string Root = "root";
    public const string Layer = "layer";
    public const string Placeholder = "placeholder";
    public const string Assembly = "assembly";
    public const string Component = "component";
    public const string Region = "region";
    public const string Project = "project";
    public const string Site = "site";
    public const string Building = "building";
    public const string Storey = "storey";
    public const string Space = "space";
}

/// <summary>
/// One node of the converted CAD structure tree: DXF layer / block placeholder, STEP assembly /
/// component, or IFC spatial element (project, site, building, storey, space) / product.
/// <see cref="TriangleCount"/>, <see cref="VertexCount"/> and <see cref="BoundingBox"/> aggregate
/// the node's own geometry and all of its descendants. Coordinates are millimetres, Y-up.
/// </summary>
public sealed class CadNode
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Kind { get; set; } = "";
    public string? SourceId { get; set; }
    public string? ClassName { get; set; }
    public string? Layer { get; set; }
    public bool Visible { get; set; } = true;
    public int TriangleCount { get; set; }
    public int VertexCount { get; set; }

    [JsonPropertyName("bbox")]
    public CadBoundingBox? BoundingBox { get; set; }

    public CadMaterialHint? Material { get; set; }

    /// <summary>DXF block reference payload for <see cref="CadNodeKinds.Placeholder"/> nodes.</summary>
    public CadBlockInsert? Insert { get; set; }

    /// <summary>DXF TEXT / MTEXT annotations (metadata only, no glyph geometry).</summary>
    public List<CadTextAnnotation> Annotations { get; set; } = new();

    public List<CadNode> Children { get; set; } = new();

    /// <summary>Depth-first enumeration starting with this node.</summary>
    public IEnumerable<CadNode> Traverse()
    {
        yield return this;
        foreach (CadNode child in Children ?? new List<CadNode>())
        {
            foreach (CadNode descendant in child.Traverse())
                yield return descendant;
        }
    }

    /// <summary>Find a node by id in this subtree (ordinal comparison), or null.</summary>
    public CadNode? Find(string id) => Traverse().FirstOrDefault(n => string.Equals(n.Id, id, StringComparison.Ordinal));
}

/// <summary>Colour / material summary kept in metadata (sRGB hex + opacity).</summary>
public sealed class CadMaterialHint
{
    public string Name { get; set; } = "";
    public string BaseColor { get; set; } = "#b4bcc8";
    public double Opacity { get; set; } = 1.0;
}

/// <summary>
/// A DXF block INSERT captured as a placeholder for equipment alignment (M8). Position, rotation
/// and scale are expressed in the converted glTF frame: millimetres, Y-up, rotation about +Y in
/// degrees (counter-clockwise seen from above), scale along X / Y / Z.
/// </summary>
public class CadBlockInsert
{
    public string BlockName { get; set; } = "";
    public string Layer { get; set; } = "";
    public string? Handle { get; set; }
    public CadVec3 Position { get; set; }
    public double RotationDeg { get; set; }
    public CadVec3 Scale { get; set; } = new(1, 1, 1);
    public Dictionary<string, string> Attributes { get; set; } = new();
}

/// <summary>Flat placeholder entry (same payload as the placeholder node's <see cref="CadNode.Insert"/> plus its node id).</summary>
public sealed class CadBlockPlaceholder : CadBlockInsert
{
    public string NodeId { get; set; } = "";
}

/// <summary>DXF TEXT / MTEXT recorded as metadata; not converted to glyph geometry.</summary>
public sealed class CadTextAnnotation
{
    public string Type { get; set; } = "TEXT";
    public string Text { get; set; } = "";
    public CadVec3 Position { get; set; }
    public double HeightMm { get; set; }
}
