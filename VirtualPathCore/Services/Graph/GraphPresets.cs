using System;
using System.Collections.Generic;
using System.Linq;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.Graph;

/// <summary>Built-in scene-graph templates that showcase common industrial layouts.</summary>
public sealed record GraphPreset(string Id, string TitleKey, string DescriptionKey, NodeGraphKind Kind, Func<GraphDocument> Build);

public static class GraphPresets
{
    public static IReadOnlyList<GraphPreset> All { get; } = new[]
    {
        new GraphPreset("inspection-line", "NgPresetInspectionLine", "NgPresetInspectionLineDesc", NodeGraphKind.Scene, BuildInspectionLine),
        new GraphPreset("pallet-stack", "NgPresetPalletStack", "NgPresetPalletStackDesc", NodeGraphKind.Scene, BuildPalletStack),
        new GraphPreset("flange-bolts", "NgPresetFlangeBolts", "NgPresetFlangeBoltsDesc", NodeGraphKind.Scene, BuildFlangeBolts),
        new GraphPreset("surface-scatter", "NgPresetSurfaceScatter", "NgPresetSurfaceScatterDesc", NodeGraphKind.Scene, BuildSurfaceScatter),
        new GraphPreset("helix-steps", "NgPresetHelixSteps", "NgPresetHelixStepsDesc", NodeGraphKind.Scene, BuildHelixSteps)
    };

    public static IEnumerable<GraphPreset> ForKind(NodeGraphKind kind) => All.Where(p => p.Kind == kind);

    public static GraphPreset? Find(string? id) => id == null ? null : All.FirstOrDefault(p => p.Id == id);

    // ---------- helpers ----------

    private static GraphNodeData Node(GraphDocument doc, string type, double x, double y, params (string Key, string Value)[] parameters)
    {
        var node = NodeRegistry.CreateNode(type, x, y);
        foreach (var (key, value) in parameters)
            node.Parameters[key] = value;
        doc.Nodes.Add(node);
        return node;
    }

    private static void Link(GraphDocument doc, GraphNodeData from, string fromPort, GraphNodeData to, string toPort)
        => doc.Connections.Add(new GraphConnectionData { FromNode = from.Id, FromPort = fromPort, ToNode = to.Id, ToPort = toPort });

    private static GraphGroupData Frame(GraphDocument doc, string titleKey, double x, double y, double width, double height)
    {
        var group = new GraphGroupData
        {
            Title = LocalizationService.Instance[titleKey],
            X = x, Y = y, Width = width, Height = height
        };
        doc.Groups.Add(group);
        return group;
    }

    // ---------- presets ----------

    private static GraphDocument BuildInspectionLine()
    {
        var doc = new GraphDocument();
        var belt = Node(doc, "Box", 60, 110, ("SizeX", "3.2"), ("SizeY", "0.12"), ("SizeZ", "0.56"), ("Bevel", "0.02"));
        var beltMat = Node(doc, "Material", 290, 110, ("R", "0.16"), ("G", "0.18"), ("B", "0.20"), ("Metallic", "0.5"), ("Roughness", "0.55"));
        var beltT = Node(doc, "Transform", 520, 110, ("Y", "0.45"));
        Link(doc, belt, "out", beltMat, "in");
        Link(doc, beltMat, "out", beltT, "in");

        var work = Node(doc, "Box", 60, 270, ("SizeX", "0.24"), ("SizeY", "0.18"), ("SizeZ", "0.24"), ("Bevel", "0.015"));
        var workMat = Node(doc, "Material", 290, 270, ("R", "0.20"), ("G", "0.55"), ("B", "0.95"), ("Metallic", "0.25"), ("Roughness", "0.35"));
        var workT = Node(doc, "Transform", 520, 270, ("X", "-1.3"), ("Y", "0.60"));
        var arr = Node(doc, "LinearArray", 750, 270, ("Count", "6"), ("SpacingX", "0.52"), ("SpacingY", "0"), ("SpacingZ", "0"));
        Link(doc, work, "out", workMat, "in");
        Link(doc, workMat, "out", workT, "in");
        Link(doc, workT, "out", arr, "in");

        var group = Node(doc, "Group", 980, 180);
        var output = Node(doc, NodeRegistry.SceneOutputType, 1190, 190);
        Link(doc, beltT, "out", group, "a");
        Link(doc, arr, "out", group, "b");
        Link(doc, group, "out", output, "a");

        Frame(doc, "NgGroupConveyor", 20, 30, 750, 170);
        Frame(doc, "NgGroupWorkpieces", 20, 230, 950, 180);
        return doc;
    }

    private static GraphDocument BuildPalletStack()
    {
        var doc = new GraphDocument();
        var carton = Node(doc, "Box", 60, 120, ("SizeX", "0.42"), ("SizeY", "0.30"), ("SizeZ", "0.32"), ("Bevel", "0.012"));
        var mat = Node(doc, "Material", 290, 120, ("R", "0.72"), ("G", "0.55"), ("B", "0.34"), ("Metallic", "0"), ("Roughness", "0.85"));
        var baseT = Node(doc, "Transform", 520, 120, ("X", "-0.46"), ("Y", "0.15"), ("Z", "-0.18"));
        var arrX = Node(doc, "LinearArray", 750, 120, ("Count", "3"), ("SpacingX", "0.46"), ("SpacingY", "0"), ("SpacingZ", "0"));
        var arrZ = Node(doc, "LinearArray", 980, 120, ("Count", "2"), ("SpacingX", "0"), ("SpacingY", "0"), ("SpacingZ", "0.36"));
        var arrY = Node(doc, "LinearArray", 1210, 120, ("Count", "3"), ("SpacingX", "0"), ("SpacingY", "0.31"), ("SpacingZ", "0"));
        var output = Node(doc, NodeRegistry.SceneOutputType, 1430, 130);
        Link(doc, carton, "out", mat, "in");
        Link(doc, mat, "out", baseT, "in");
        Link(doc, baseT, "out", arrX, "in");
        Link(doc, arrX, "out", arrZ, "in");
        Link(doc, arrZ, "out", arrY, "in");
        Link(doc, arrY, "out", output, "a");
        Frame(doc, "NgGroupCartons", 20, 40, 1390, 200);
        return doc;
    }

    private static GraphDocument BuildFlangeBolts()
    {
        var doc = new GraphDocument();
        var plate = Node(doc, "Cylinder", 60, 100, ("Radius", "0.45"), ("Height", "0.08"), ("Bevel", "0.008"), ("Sides", "40"));
        var plateMat = Node(doc, "Material", 290, 100, ("R", "0.62"), ("G", "0.65"), ("B", "0.70"), ("Metallic", "0.85"), ("Roughness", "0.3"));
        var plateT = Node(doc, "Transform", 520, 100, ("Y", "0.04"));
        Link(doc, plate, "out", plateMat, "in");
        Link(doc, plateMat, "out", plateT, "in");

        var bolt = Node(doc, "Cylinder", 60, 270, ("Radius", "0.035"), ("Height", "0.11"), ("Bevel", "0.004"), ("Sides", "16"));
        var boltMat = Node(doc, "Material", 290, 270, ("R", "0.86"), ("G", "0.68"), ("B", "0.28"), ("Metallic", "0.85"), ("Roughness", "0.28"));
        var boltT = Node(doc, "Transform", 520, 270, ("X", "0.32"), ("Y", "0.095"));
        var circle = Node(doc, "CircularArray", 750, 270, ("Count", "8"), ("TotalAngle", "360"), ("Axis", "Y"));
        Link(doc, bolt, "out", boltMat, "in");
        Link(doc, boltMat, "out", boltT, "in");
        Link(doc, boltT, "out", circle, "in");

        var group = Node(doc, "Group", 990, 170);
        var output = Node(doc, NodeRegistry.SceneOutputType, 1200, 180);
        Link(doc, plateT, "out", group, "a");
        Link(doc, circle, "out", group, "b");
        Link(doc, group, "out", output, "a");
        Frame(doc, "NgGroupFlange", 20, 30, 750, 160);
        Frame(doc, "NgGroupBolts", 20, 230, 950, 170);
        return doc;
    }

    private static GraphDocument BuildSurfaceScatter()
    {
        var doc = new GraphDocument();
        var plate = Node(doc, "Box", 60, 100, ("SizeX", "2.2"), ("SizeY", "0.06"), ("SizeZ", "1.6"), ("Bevel", "0.01"));
        var plateMat = Node(doc, "Material", 290, 100, ("R", "0.22"), ("G", "0.24"), ("B", "0.27"), ("Metallic", "0.4"), ("Roughness", "0.6"));
        var plateT = Node(doc, "Transform", 520, 100, ("Y", "0.03"));
        Link(doc, plate, "out", plateMat, "in");
        Link(doc, plateMat, "out", plateT, "in");

        var chip = Node(doc, "Cube", 60, 290, ("Size", "0.16"));
        var chipMat = Node(doc, "Material", 290, 290, ("R", "0.95"), ("G", "0.55"), ("B", "0.18"), ("Metallic", "0.2"), ("Roughness", "0.4"));
        Link(doc, chip, "out", chipMat, "in");

        var scatter = Node(doc, "SurfaceScatter", 750, 190,
            ("Count", "14"), ("Seed", "42"), ("Offset", "0.08"), ("AlignToNormal", "true"), ("ScaleJitter", "0.25"));
        Link(doc, plateT, "out", scatter, "surface");
        Link(doc, chipMat, "out", scatter, "prototype");

        var group = Node(doc, "Group", 990, 170);
        var output = Node(doc, NodeRegistry.SceneOutputType, 1200, 180);
        Link(doc, plateT, "out", group, "a");
        Link(doc, scatter, "out", group, "b");
        Link(doc, group, "out", output, "a");
        Frame(doc, "NgGroupPlate", 20, 30, 750, 160);
        Frame(doc, "NgGroupParts", 20, 250, 700, 150);
        return doc;
    }

    private static GraphDocument BuildHelixSteps()
    {
        var doc = new GraphDocument();
        var step = Node(doc, "Box", 60, 120, ("SizeX", "0.34"), ("SizeY", "0.05"), ("SizeZ", "0.20"), ("Bevel", "0.008"));
        var mat = Node(doc, "Material", 290, 120, ("R", "0.55"), ("G", "0.60"), ("B", "0.68"), ("Metallic", "0.55"), ("Roughness", "0.4"));
        var lift = Node(doc, "Transform", 520, 120, ("Y", "0.04"));
        var path = Node(doc, "PathArray", 750, 120,
            ("Mode", "Helix"), ("Count", "18"), ("Radius", "0.85"), ("Turns", "2"), ("Rise", "1.3"), ("StartAngle", "0"));
        var output = Node(doc, NodeRegistry.SceneOutputType, 970, 130);
        Link(doc, step, "out", mat, "in");
        Link(doc, mat, "out", lift, "in");
        Link(doc, lift, "out", path, "in");
        Link(doc, path, "out", output, "a");
        Frame(doc, "NgGroupSteps", 20, 40, 940, 190);
        return doc;
    }
}
