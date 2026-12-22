using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.Graph;

/// <summary>
/// Registry of every built-in node type for the scene graph and the logic (visual script)
/// graph. Definitions carry localisation keys, typed ports, parameter schemas and the pure
/// evaluation / execution delegates used by <see cref="SceneGraphEvaluator"/> and
/// <see cref="VisualScriptRuntime"/>.
/// </summary>
public static class NodeRegistry
{
    private static readonly Dictionary<string, NodeDefinition> Definitions = new();
    private static readonly List<NodeDefinition> Ordered = new();

    public const string SceneOutputType = "SceneOutput";

    static NodeRegistry()
    {
        RegisterSceneNodes();
        RegisterLogicNodes();
    }

    public static IReadOnlyList<NodeDefinition> All => Ordered;
    public static IEnumerable<NodeDefinition> ForKind(NodeGraphKind kind) => Ordered.Where(d => d.Kind == kind);
    public static NodeDefinition? Find(string? type) => type != null && Definitions.TryGetValue(type, out var def) ? def : null;

    public static GraphNodeData CreateNode(string type, double x, double y)
    {
        var def = Find(type) ?? throw new ArgumentException($"Unknown node type: {type}", nameof(type));
        var node = new GraphNodeData { Type = type, X = x, Y = y };
        foreach (var param in def.Params)
            node.Parameters[param.Id] = param.DefaultValue;
        return node;
    }

    /// <summary>Starter scene graph: a parametric box wired into a Scene Output node.</summary>
    public static GraphDocument CreateDefaultSceneGraph()
    {
        var box = CreateNode("Box", 120, 160);
        var output = CreateNode(SceneOutputType, 460, 170);
        var doc = new GraphDocument();
        doc.Nodes.Add(box);
        doc.Nodes.Add(output);
        doc.Connections.Add(new GraphConnectionData { FromNode = box.Id, FromPort = "out", ToNode = output.Id, ToPort = "a" });
        return doc;
    }

    /// <summary>Empty scene graph containing only a Scene Output node (used for projects saved without a graph).</summary>
    public static GraphDocument CreateEmptySceneGraph()
    {
        var doc = new GraphDocument();
        doc.Nodes.Add(CreateNode(SceneOutputType, 460, 170));
        return doc;
    }

    public static GraphDocument CreateDefaultLogicGraph() => new();

    // ---------- definition builders ----------

    private static NodePort In(string id, string labelKey, NodePortType type, bool optional = false) => new(id, labelKey, type, optional);

    private static NodeParamDef PFloat(string id, string labelKey, float def, float min = float.NegativeInfinity, float max = float.PositiveInfinity, float step = 0.1f, string format = "0.##")
        => new(id, labelKey, NodeParamKind.Float, def.ToString("R", CultureInfo.InvariantCulture), min, max, step, format);

    private static NodeParamDef PInt(string id, string labelKey, int def, int min = int.MinValue, int max = int.MaxValue, float step = 1f)
        => new(id, labelKey, NodeParamKind.Int, def.ToString(CultureInfo.InvariantCulture), min, max, step, "0");

    private static NodeParamDef PBool(string id, string labelKey, bool def)
        => new(id, labelKey, NodeParamKind.Bool, def ? "true" : "false");

    private static NodeParamDef PEnum(string id, string labelKey, string def, string[] options, string[]? optionLabels = null)
        => new(id, labelKey, NodeParamKind.Enum, def, Options: options, OptionLabelKeys: optionLabels);

    private static NodeParamDef PRef(string id, string labelKey)
        => new(id, labelKey, NodeParamKind.SceneObjectRef, "");

    private static string[] AxisOptions => new[] { "X", "Y", "Z" };
    private static readonly string[] EasingOptions = { "Linear", "EaseIn", "EaseOut", "EaseInOut", "Step" };
    private static readonly string[] EasingLabelKeys = { "EaseLinear", "EaseIn", "EaseOut", "EaseInOut", "EaseStep" };

    private static void Add(NodeDefinition def)
    {
        Definitions[def.Type] = def;
        Ordered.Add(def);
    }

    private static Dictionary<string, object?> One(string port, object? value) => new() { [port] = value };

    private static Material DefaultMaterial() => new()
    {
        Name = "Graph",
        Albedo = new Vector4D<float>(0.72f, 0.75f, 0.79f, 1f),
        Metallic = 0.35f,
        Roughness = 0.4f
    };

    private static GraphItem ParametricItem(string name, ParametricPrimitive parameters)
    {
        var p = parameters.Clone().Clamp();
        return new GraphItem
        {
            Name = name,
            Mesh = p.BuildMesh(),
            Material = DefaultMaterial(),
            Parametric = p
        };
    }

    private static int AxisIndex(string axis) => axis switch { "X" => 0, "Y" => 1, "Z" => 2, _ => 1 };

    private static Vector3D<float> MirrorVector(Vector3D<float> v, int axis) => axis switch
    {
        0 => new Vector3D<float>(-v.X, v.Y, v.Z),
        1 => new Vector3D<float>(v.X, -v.Y, v.Z),
        _ => new Vector3D<float>(v.X, v.Y, -v.Z)
    };

    /// <summary>Mirror a rotation across a principal plane through the origin (S · R · S).</summary>
    private static Quaternion<float> MirrorRotation(Quaternion<float> q, int axis) => axis switch
    {
        0 => new Quaternion<float>(q.X, -q.Y, -q.Z, q.W),
        1 => new Quaternion<float>(-q.X, q.Y, -q.Z, q.W),
        _ => new Quaternion<float>(-q.X, -q.Y, q.Z, q.W)
    };

    /// <summary>Mirror a mesh across a principal plane, flipping triangle winding to keep normals outward.</summary>
    private static MeshData MirrorMesh(MeshData mesh, int axis)
    {
        var vertices = new Vertex[mesh.Vertices.Length];
        for (int i = 0; i < vertices.Length; i++)
        {
            var v = mesh.Vertices[i];
            vertices[i] = new Vertex(
                MirrorVector(v.Position, axis),
                MirrorVector(v.Normal, axis),
                MirrorVector(v.Tangent, axis),
                MirrorVector(v.Bitangent, axis),
                v.Color,
                v.TexCoord);
        }
        var indices = (uint[])mesh.Indices.Clone();
        for (int i = 0; i + 2 < indices.Length; i += 3)
            (indices[i + 1], indices[i + 2]) = (indices[i + 2], indices[i + 1]);
        return new MeshData(vertices, indices);
    }

    /// <summary>Shortest-arc rotation taking <paramref name="from"/> to <paramref name="to"/> (unit vectors).</summary>
    private static Quaternion<float> FromToRotation(Vector3D<float> from, Vector3D<float> to)
    {
        float dot = Math.Clamp(from.X * to.X + from.Y * to.Y + from.Z * to.Z, -1f, 1f);
        if (dot > 0.99999f)
            return Quaternion<float>.Identity;
        if (dot < -0.99999f)
            return Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitX, MathF.PI);
        var axis = Vector3D.Cross(from, to);
        float len = MathF.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
        if (len < 1e-8f)
            return Quaternion<float>.Identity;
        return Quaternion<float>.CreateFromAxisAngle(axis * (1f / len), MathF.Acos(dot));
    }

    // ---------- scene graph nodes ----------

    private static void RegisterSceneNodes()
    {
        Add(new NodeDefinition
        {
            Type = "Box", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeBox", DescriptionKey = "NgNodeBoxDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PFloat("SizeX", "NgPSizeX", 0.6f, 0.001f, 1000f, 0.05f, "0.###"),
                PFloat("SizeY", "NgPSizeY", 0.4f, 0.001f, 1000f, 0.05f, "0.###"),
                PFloat("SizeZ", "NgPSizeZ", 0.4f, 0.001f, 1000f, 0.05f, "0.###"),
                PFloat("Bevel", "NgPBevel", 0.01f, 0f, 100f, 0.005f, "0.###")
            },
            EvaluateScene = ctx => One("out", ParametricItem("Box", ParametricPrimitive.CreateBox(
                ctx.Float("SizeX", 0.6f), ctx.Float("SizeY", 0.4f), ctx.Float("SizeZ", 0.4f), ctx.Float("Bevel", 0.01f))))
        });

        Add(new NodeDefinition
        {
            Type = "Cylinder", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeCylinder", DescriptionKey = "NgNodeCylinderDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PFloat("Radius", "NgPRadius", 0.15f, 0.001f, 500f, 0.01f, "0.###"),
                PFloat("Height", "NgPHeight", 0.4f, 0.001f, 1000f, 0.05f, "0.###"),
                PFloat("Bevel", "NgPBevel", 0.01f, 0f, 100f, 0.005f, "0.###"),
                PInt("Sides", "NgPSides", 24, 8, 128)
            },
            EvaluateScene = ctx => One("out", ParametricItem("Cylinder", ParametricPrimitive.CreateCylinder(
                ctx.Float("Radius", 0.15f), ctx.Float("Height", 0.4f), ctx.Float("Bevel", 0.01f), ctx.Int("Sides", 24))))
        });

        Add(new NodeDefinition
        {
            Type = "Tube", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeTube", DescriptionKey = "NgNodeTubeDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PFloat("OuterRadius", "NgPOuterRadius", 0.15f, 0.001f, 500f, 0.01f, "0.###"),
                PFloat("InnerRadius", "NgPInnerRadius", 0.10f, 0.0005f, 500f, 0.01f, "0.###"),
                PFloat("Height", "NgPHeight", 0.3f, 0.001f, 1000f, 0.05f, "0.###"),
                PInt("Sides", "NgPSides", 24, 8, 128)
            },
            EvaluateScene = ctx => One("out", ParametricItem("Tube", ParametricPrimitive.CreateTube(
                ctx.Float("OuterRadius", 0.15f), ctx.Float("InnerRadius", 0.10f), ctx.Float("Height", 0.3f), ctx.Int("Sides", 24))))
        });

        Add(new NodeDefinition
        {
            Type = "Prism", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodePrism", DescriptionKey = "NgNodePrismDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PInt("Sides", "NgPSides", 6, 3, 64),
                PFloat("Circumradius", "NgPCircumradius", 0.15f, 0.001f, 500f, 0.01f, "0.###"),
                PFloat("Height", "NgPHeight", 0.3f, 0.001f, 1000f, 0.05f, "0.###")
            },
            EvaluateScene = ctx => One("out", ParametricItem("Prism", ParametricPrimitive.CreatePrism(
                ctx.Int("Sides", 6), ctx.Float("Circumradius", 0.15f), ctx.Float("Height", 0.3f))))
        });

        Add(new NodeDefinition
        {
            Type = "Cube", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeCube", DescriptionKey = "NgNodeCubeDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[] { PFloat("Size", "NgPSize", 1f, 0.001f, 1000f, 0.1f, "0.##") },
            EvaluateScene = ctx =>
            {
                float size = ctx.Float("Size", 1f);
                MeshFactory.GetCube(out Vertex[] v, out uint[] i, size * 0.5f);
                return One("out", new GraphItem { Name = "Cube", Mesh = new MeshData(v, i), Material = DefaultMaterial() });
            }
        });

        Add(new NodeDefinition
        {
            Type = "Sphere", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeSphere", DescriptionKey = "NgNodeSphereDesc", CategoryKey = "NgCatGeometry",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[] { PFloat("Radius", "NgPRadius", 0.5f, 0.001f, 500f, 0.05f, "0.##") },
            EvaluateScene = ctx =>
            {
                MeshFactory.GetSphere(out Vertex[] v, out uint[] i, ctx.Float("Radius", 0.5f), 16, 16);
                return One("out", new GraphItem { Name = "Sphere", Mesh = new MeshData(v, i), Material = DefaultMaterial() });
            }
        });

        Add(new NodeDefinition
        {
            Type = "Transform", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeTransform", DescriptionKey = "NgNodeTransformDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Item) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PFloat("X", "NgPX", 0f, -1000f, 1000f, 0.05f),
                PFloat("Y", "NgPY", 0f, -1000f, 1000f, 0.05f),
                PFloat("Z", "NgPZ", 0f, -1000f, 1000f, 0.05f),
                PFloat("RotX", "NgPRotX", 0f, -360f, 360f, 5f, "0.#"),
                PFloat("RotY", "NgPRotY", 0f, -360f, 360f, 5f, "0.#"),
                PFloat("RotZ", "NgPRotZ", 0f, -360f, 360f, 5f, "0.#"),
                PFloat("ScaleX", "NgPScaleX", 1f, 0.01f, 1000f, 0.05f, "0.##"),
                PFloat("ScaleY", "NgPScaleY", 1f, 0.01f, 1000f, 0.05f, "0.##"),
                PFloat("ScaleZ", "NgPScaleZ", 1f, 0.01f, 1000f, 0.05f, "0.##")
            },
            EvaluateScene = ctx =>
            {
                var item = ctx.InputItem("in");
                if (item == null) return One("out", null);
                var copy = item.Clone();
                copy.Position = item.Position + new Vector3D<float>(ctx.Float("X"), ctx.Float("Y"), ctx.Float("Z"));
                const float degToRad = MathF.PI / 180f;
                var euler = new Vector3D<float>(ctx.Float("RotX"), ctx.Float("RotY"), ctx.Float("RotZ")) * degToRad;
                copy.Rotation = GraphMath.Normalize(euler.ToQuaternion() * item.Rotation);
                copy.Scale = new Vector3D<float>(
                    item.Scale.X * ctx.Float("ScaleX", 1f),
                    item.Scale.Y * ctx.Float("ScaleY", 1f),
                    item.Scale.Z * ctx.Float("ScaleZ", 1f));
                return One("out", copy);
            }
        });

        Add(new NodeDefinition
        {
            Type = "LinearArray", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeLinearArray", DescriptionKey = "NgNodeLinearArrayDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PInt("Count", "NgPCount", 3, 1, 500),
                PFloat("SpacingX", "NgPSpacingX", 0.6f, -1000f, 1000f, 0.05f, "0.###"),
                PFloat("SpacingY", "NgPSpacingY", 0f, -1000f, 1000f, 0.05f, "0.###"),
                PFloat("SpacingZ", "NgPSpacingZ", 0f, -1000f, 1000f, 0.05f, "0.###")
            },
            EvaluateScene = ctx =>
            {
                var items = ctx.InputItems("in");
                int count = Math.Clamp(ctx.Int("Count", 3), 1, 500);
                var spacing = new Vector3D<float>(ctx.Float("SpacingX", 0.6f), ctx.Float("SpacingY"), ctx.Float("SpacingZ"));
                var output = new List<GraphItem>();
                foreach (var item in items)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var copy = item.Clone();
                        if (i > 0) copy.Name = $"{item.Name}_{i}";
                        copy.Position = item.Position + spacing * i;
                        output.Add(copy);
                    }
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "CircularArray", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeCircularArray", DescriptionKey = "NgNodeCircularArrayDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PInt("Count", "NgPCount", 6, 1, 500),
                PFloat("TotalAngle", "NgPTotalAngle", 360f, -360f, 360f, 15f, "0.#"),
                PEnum("Axis", "NgPAxis", "Y", AxisOptions)
            },
            EvaluateScene = ctx =>
            {
                var items = ctx.InputItems("in");
                int count = Math.Clamp(ctx.Int("Count", 6), 1, 500);
                float total = ctx.Float("TotalAngle", 360f);
                if (MathF.Abs(total) < 1e-3f) total = 360f;
                int axis = AxisIndex(ctx.Str("Axis", "Y"));
                var axisUnit = CadArrayMath.AxisUnit(axis);
                var angles = CadArrayMath.CircularCopyAngles(count, total);
                var output = new List<GraphItem>();
                foreach (var item in items)
                {
                    output.Add(item.Clone());
                    for (int i = 0; i < angles.Length; i++)
                    {
                        float angle = angles[i];
                        var copy = item.Clone();
                        copy.Name = $"{item.Name}_{i + 1}";
                        copy.Position = CadArrayMath.RotateAroundAxis(item.Position, axis, angle);
                        copy.Rotation = GraphMath.Normalize(Quaternion<float>.CreateFromAxisAngle(axisUnit, angle) * item.Rotation);
                        output.Add(copy);
                    }
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Align", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeAlign", DescriptionKey = "NgNodeAlignDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PEnum("Axis", "NgPAxis", "X", AxisOptions),
                PEnum("Edge", "NgPEdge", "Center", new[] { "Min", "Center", "Max" }, new[] { "NgEnumMin", "NgEnumCenter", "NgEnumMax" })
            },
            EvaluateScene = ctx =>
            {
                var items = ctx.InputItems("in");
                var output = items.Select(i => i.Clone()).ToList();
                if (items.Count < 2) return One("out", output);
                int axis = AxisIndex(ctx.Str("Axis", "X"));
                var edge = ctx.Str("Edge", "Center") switch
                {
                    "Min" => AlignEdge.Min,
                    "Max" => AlignEdge.Max,
                    _ => AlignEdge.Center
                };
                var bounds = items.Select(GraphGeometry.GetWorldBounds).ToList();
                var union = CadPlacement.Union(bounds);
                for (int i = 0; i < items.Count; i++)
                    output[i].Position += CadPlacement.AlignOffset(bounds[i], union, axis, edge);
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "DropToFloor", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeDropToFloor", DescriptionKey = "NgNodeDropToFloorDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            EvaluateScene = ctx =>
            {
                var output = new List<GraphItem>();
                foreach (var item in ctx.InputItems("in"))
                {
                    var copy = item.Clone();
                    var bounds = GraphGeometry.GetWorldBounds(item);
                    copy.Position = new Vector3D<float>(copy.Position.X, copy.Position.Y - bounds.Min.Y, copy.Position.Z);
                    output.Add(copy);
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Scatter", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeScatter", DescriptionKey = "NgNodeScatterDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Item) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PInt("Count", "NgPCount", 5, 1, 1000),
                PInt("Seed", "NgPSeed", 42, -100000, 100000),
                PFloat("AreaX", "NgPAreaX", 2f, 0f, 1000f, 0.1f, "0.##"),
                PFloat("AreaZ", "NgPAreaZ", 2f, 0f, 1000f, 0.1f, "0.##"),
                PBool("RandomYaw", "NgPRandomYaw", true),
                PFloat("ScaleJitter", "NgPScaleJitter", 0f, 0f, 0.9f, 0.05f, "0.##")
            },
            EvaluateScene = ctx =>
            {
                var item = ctx.InputItem("in");
                var output = new List<GraphItem>();
                if (item == null) return One("out", output);
                int count = Math.Clamp(ctx.Int("Count", 5), 1, 1000);
                int seed = ctx.Int("Seed", 42);
                float areaX = MathF.Max(0f, ctx.Float("AreaX", 2f));
                float areaZ = MathF.Max(0f, ctx.Float("AreaZ", 2f));
                bool randomYaw = ctx.Bool("RandomYaw", true);
                float jitter = Math.Clamp(ctx.Float("ScaleJitter"), 0f, 0.9f);
                for (int i = 0; i < count; i++)
                {
                    var copy = item.Clone();
                    copy.Name = $"{item.Name}_{i}";
                    float dx = (GraphMath.HashToUnit(seed, i * 4) - 0.5f) * areaX;
                    float dz = (GraphMath.HashToUnit(seed, i * 4 + 1) - 0.5f) * areaZ;
                    copy.Position = item.Position + new Vector3D<float>(dx, 0f, dz);
                    if (randomYaw)
                    {
                        float yaw = GraphMath.HashToUnit(seed, i * 4 + 2) * MathF.PI * 2f;
                        copy.Rotation = GraphMath.Normalize(Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, yaw) * item.Rotation);
                    }
                    if (jitter > 0f)
                    {
                        float scale = 1f + (GraphMath.HashToUnit(seed, i * 4 + 3) * 2f - 1f) * jitter;
                        copy.Scale = item.Scale * scale;
                    }
                    output.Add(copy);
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Mirror", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeMirror", DescriptionKey = "NgNodeMirrorDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[] { PEnum("Axis", "NgPAxis", "X", AxisOptions) },
            EvaluateScene = ctx =>
            {
                int axis = AxisIndex(ctx.Str("Axis", "X"));
                var output = new List<GraphItem>();
                foreach (var item in ctx.InputItems("in"))
                {
                    var copy = item.Clone();
                    copy.Name = $"{item.Name}_mirror";
                    copy.Mesh = MirrorMesh(item.Mesh, axis);
                    copy.Position = MirrorVector(item.Position, axis);
                    copy.Rotation = MirrorRotation(item.Rotation, axis);
                    copy.Parametric = null;
                    output.Add(copy);
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "PathArray", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodePathArray", DescriptionKey = "NgNodePathArrayDesc", CategoryKey = "NgCatTransform",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Items) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PEnum("Mode", "NgPMode", "Line", new[] { "Line", "Helix" }, new[] { "NgEnumLine", "NgEnumHelix" }),
                PInt("Count", "NgPCount", 6, 1, 500),
                PFloat("StartX", "NgPStartX", 0f, -1000f, 1000f, 0.05f),
                PFloat("StartY", "NgPStartY", 0f, -1000f, 1000f, 0.05f),
                PFloat("StartZ", "NgPStartZ", 0f, -1000f, 1000f, 0.05f),
                PFloat("EndX", "NgPEndX", 2f, -1000f, 1000f, 0.05f),
                PFloat("EndY", "NgPEndY", 0f, -1000f, 1000f, 0.05f),
                PFloat("EndZ", "NgPEndZ", 0f, -1000f, 1000f, 0.05f),
                PFloat("Radius", "NgPRadius", 0.8f, 0.001f, 500f, 0.05f),
                PFloat("Turns", "NgPTurns", 2f, 0.05f, 50f, 0.1f),
                PFloat("Rise", "NgPRise", 1.2f, -1000f, 1000f, 0.05f),
                PFloat("StartAngle", "NgPStartAngle", 0f, -360f, 360f, 5f, "0.#")
            },
            EvaluateScene = ctx =>
            {
                var items = ctx.InputItems("in");
                int count = Math.Clamp(ctx.Int("Count", 6), 1, 500);
                bool helix = ctx.Str("Mode", "Line") == "Helix";
                var start = new Vector3D<float>(ctx.Float("StartX"), ctx.Float("StartY"), ctx.Float("StartZ"));
                var end = new Vector3D<float>(ctx.Float("EndX", 2f), ctx.Float("EndY"), ctx.Float("EndZ"));
                float radius = ctx.Float("Radius", 0.8f);
                float turns = ctx.Float("Turns", 2f);
                float rise = ctx.Float("Rise", 1.2f);
                float startAngle = ctx.Float("StartAngle") * MathF.PI / 180f;
                var output = new List<GraphItem>();
                foreach (var item in items)
                {
                    for (int i = 0; i < count; i++)
                    {
                        float t = count == 1 ? 0f : i / (float)(count - 1);
                        Vector3D<float> offset;
                        if (helix)
                        {
                            float angle = startAngle + t * turns * MathF.PI * 2f;
                            offset = new Vector3D<float>(radius * MathF.Cos(angle), t * rise, radius * MathF.Sin(angle));
                        }
                        else
                        {
                            offset = GraphMath.Lerp(start, end, t);
                        }
                        var copy = item.Clone();
                        if (i > 0) copy.Name = $"{item.Name}_{i}";
                        copy.Position = item.Position + offset;
                        output.Add(copy);
                    }
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Instance", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeInstance", DescriptionKey = "NgNodeInstanceDesc", CategoryKey = "NgCatTransform",
            Inputs = new[]
            {
                In("points", "NgPortPoints", NodePortType.Items),
                In("prototype", "NgPortPrototype", NodePortType.Item)
            },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            EvaluateScene = ctx =>
            {
                var prototype = ctx.InputItem("prototype");
                var output = new List<GraphItem>();
                if (prototype == null) return One("out", output);
                int index = 0;
                foreach (var marker in ctx.InputItems("points"))
                {
                    var copy = prototype.Clone();
                    copy.Name = $"{prototype.Name}_{index++}";
                    copy.Position = marker.Position;
                    copy.Rotation = GraphMath.Normalize(marker.Rotation * prototype.Rotation);
                    copy.Scale = new Vector3D<float>(
                        marker.Scale.X * prototype.Scale.X,
                        marker.Scale.Y * prototype.Scale.Y,
                        marker.Scale.Z * prototype.Scale.Z);
                    output.Add(copy);
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "SurfaceScatter", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeSurfaceScatter", DescriptionKey = "NgNodeSurfaceScatterDesc", CategoryKey = "NgCatTransform",
            Inputs = new[]
            {
                In("surface", "NgPortSurface", NodePortType.Items),
                In("prototype", "NgPortPrototype", NodePortType.Item)
            },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            Params = new[]
            {
                PInt("Count", "NgPCount", 14, 1, 1000),
                PInt("Seed", "NgPSeed", 42, -100000, 100000),
                PFloat("Offset", "NgPOffset", 0f, -100f, 100f, 0.01f, "0.###"),
                PFloat("MinNormalY", "NgPMinNormalY", 0.5f, -1f, 1f, 0.1f, "0.##"),
                PBool("AlignToNormal", "NgPAlignToNormal", true),
                PFloat("ScaleJitter", "NgPScaleJitter", 0f, 0f, 0.9f, 0.05f, "0.##")
            },
            EvaluateScene = ctx =>
            {
                var prototype = ctx.InputItem("prototype");
                var surfaces = ctx.InputItems("surface");
                var output = new List<GraphItem>();
                if (prototype == null || surfaces.Count == 0) return One("out", output);

                float minNormalY = Math.Clamp(ctx.Float("MinNormalY", 0.5f), -1f, 1f);
                var triangles = new List<(Vector3D<float> A, Vector3D<float> B, Vector3D<float> C, Vector3D<float> N, float Area)>();
                float totalArea = 0f;
                foreach (var surface in surfaces)
                {
                    var mesh = surface.Mesh;
                    if (mesh == null || mesh.Vertices.Length == 0) continue;
                    var world = Matrix4X4.CreateScale(surface.Scale) *
                                Matrix4X4.CreateFromQuaternion(surface.Rotation) *
                                Matrix4X4.CreateTranslation(surface.Position);
                    var idx = mesh.Indices;
                    for (int i = 0; i + 2 < idx.Length; i += 3)
                    {
                        var a = Vector3D.Transform(mesh.Vertices[idx[i]].Position, world);
                        var b = Vector3D.Transform(mesh.Vertices[idx[i + 1]].Position, world);
                        var c = Vector3D.Transform(mesh.Vertices[idx[i + 2]].Position, world);
                        var cross = Vector3D.Cross(b - a, c - a);
                        float len = MathF.Sqrt(cross.X * cross.X + cross.Y * cross.Y + cross.Z * cross.Z);
                        if (len < 1e-10f) continue;
                        var normal = cross * (1f / len);
                        if (normal.Y < minNormalY) continue;
                        float area = len * 0.5f;
                        totalArea += area;
                        triangles.Add((a, b, c, normal, area));
                    }
                }
                if (triangles.Count == 0 || totalArea <= 1e-10f) return One("out", output);

                int count = Math.Clamp(ctx.Int("Count", 14), 1, 1000);
                int seed = ctx.Int("Seed", 42);
                float offset = ctx.Float("Offset");
                bool align = ctx.Bool("AlignToNormal", true);
                float jitter = Math.Clamp(ctx.Float("ScaleJitter"), 0f, 0.9f);
                for (int i = 0; i < count; i++)
                {
                    float pick = GraphMath.HashToUnit(seed, i * 5) * totalArea;
                    float acc = 0f;
                    var tri = triangles[^1];
                    foreach (var candidate in triangles)
                    {
                        acc += candidate.Area;
                        if (pick <= acc)
                        {
                            tri = candidate;
                            break;
                        }
                    }
                    float u = GraphMath.HashToUnit(seed, i * 5 + 1);
                    float v = GraphMath.HashToUnit(seed, i * 5 + 2);
                    if (u + v > 1f)
                    {
                        u = 1f - u;
                        v = 1f - v;
                    }
                    var point = tri.A + (tri.B - tri.A) * u + (tri.C - tri.A) * v;
                    var copy = prototype.Clone();
                    copy.Name = $"{prototype.Name}_{i}";
                    copy.Position = point + tri.N * offset;
                    if (align)
                        copy.Rotation = GraphMath.Normalize(FromToRotation(Vector3D<float>.UnitY, tri.N) * prototype.Rotation);
                    if (jitter > 0f)
                    {
                        float scale = 1f + (GraphMath.HashToUnit(seed, i * 5 + 3) * 2f - 1f) * jitter;
                        copy.Scale = prototype.Scale * scale;
                    }
                    output.Add(copy);
                }
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Material", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeMaterial", DescriptionKey = "NgNodeMaterialDesc", CategoryKey = "NgCatAppearance",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Item) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Item) },
            Params = new[]
            {
                PFloat("R", "NgPRed", 0.30f, 0f, 1f, 0.02f),
                PFloat("G", "NgPGreen", 0.62f, 0f, 1f, 0.02f),
                PFloat("B", "NgPBlue", 0.90f, 0f, 1f, 0.02f),
                PFloat("Metallic", "NgPMetallic", 0.25f, 0f, 1f, 0.05f),
                PFloat("Roughness", "NgPRoughness", 0.45f, 0f, 1f, 0.05f)
            },
            EvaluateScene = ctx =>
            {
                var item = ctx.InputItem("in");
                if (item == null) return One("out", null);
                var copy = item.Clone();
                copy.Material.Albedo = new Vector4D<float>(
                    Math.Clamp(ctx.Float("R", 0.3f), 0f, 1f),
                    Math.Clamp(ctx.Float("G", 0.62f), 0f, 1f),
                    Math.Clamp(ctx.Float("B", 0.9f), 0f, 1f), 1f);
                copy.Material.Metallic = Math.Clamp(ctx.Float("Metallic", 0.25f), 0f, 1f);
                copy.Material.Roughness = Math.Clamp(ctx.Float("Roughness", 0.45f), 0f, 1f);
                return One("out", copy);
            }
        });

        Add(new NodeDefinition
        {
            Type = "Group", Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeGroup", DescriptionKey = "NgNodeGroupDesc", CategoryKey = "NgCatOutput",
            Inputs = new[]
            {
                In("a", "NgPortA", NodePortType.Items, true),
                In("b", "NgPortB", NodePortType.Items, true),
                In("c", "NgPortC", NodePortType.Items, true)
            },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Items) },
            EvaluateScene = ctx =>
            {
                var output = new List<GraphItem>();
                output.AddRange(ctx.InputItems("a"));
                output.AddRange(ctx.InputItems("b"));
                output.AddRange(ctx.InputItems("c"));
                return One("out", output);
            }
        });

        Add(new NodeDefinition
        {
            Type = SceneOutputType, Kind = NodeGraphKind.Scene,
            TitleKey = "NgNodeSceneOutput", DescriptionKey = "NgNodeSceneOutputDesc", CategoryKey = "NgCatOutput",
            Inputs = new[]
            {
                In("a", "NgPortA", NodePortType.Items, true),
                In("b", "NgPortB", NodePortType.Items, true),
                In("c", "NgPortC", NodePortType.Items, true)
            },
            EvaluateScene = ctx =>
            {
                var output = new List<GraphItem>();
                output.AddRange(ctx.InputItems("a"));
                output.AddRange(ctx.InputItems("b"));
                output.AddRange(ctx.InputItems("c"));
                return One("items", output);
            }
        });
    }

    // ---------- logic graph nodes ----------

    private static void RegisterLogicNodes()
    {
        Add(new NodeDefinition
        {
            Type = "OnStart", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeOnStart", DescriptionKey = "NgNodeOnStartDesc", CategoryKey = "NgCatEvents",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            ExecuteLogic = ctx => ctx.FireExec("out")
        });

        Add(new NodeDefinition
        {
            Type = "OnTick", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeOnTick", DescriptionKey = "NgNodeOnTickDesc", CategoryKey = "NgCatEvents",
            Outputs = new[]
            {
                In("out", "NgPortOut", NodePortType.Exec),
                In("delta", "NgPortDelta", NodePortType.Number),
                In("time", "NgPortTime", NodePortType.Number)
            },
            ExecuteLogic = ctx => ctx.FireExec("out"),
            EvaluateData = (ctx, portId) => portId == "delta" ? ctx.Runtime.LastDelta : (float)ctx.Runtime.Time
        });

        Add(new NodeDefinition
        {
            Type = "OnTime", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeOnTime", DescriptionKey = "NgNodeOnTimeDesc", CategoryKey = "NgCatEvents",
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[] { PFloat("At", "NgPAt", 1f, 0f, 3600f, 0.1f, "0.##") },
            ExecuteLogic = ctx =>
            {
                float at = ctx.ParamFloat("At", 1f);
                if (ctx.Runtime.Time + 1e-6 >= at && ctx.Runtime.MarkEventFired(ctx.Node.Id))
                    ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "Move", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeMove", DescriptionKey = "NgNodeMoveDesc", CategoryKey = "NgCatActions",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[]
            {
                PRef("Target", "NgPTarget"),
                PEnum("Mode", "NgPMode", "Add", new[] { "Add", "To" }, new[] { "NgEnumAdd", "NgEnumTo" }),
                PFloat("X", "NgPX", 0f, -1000f, 1000f, 0.05f),
                PFloat("Y", "NgPY", 0f, -1000f, 1000f, 0.05f),
                PFloat("Z", "NgPZ", 0f, -1000f, 1000f, 0.05f),
                PFloat("Duration", "NgPDuration", 1f, 0f, 3600f, 0.1f, "0.##"),
                PEnum("Easing", "NgPEasing", "Linear", EasingOptions, EasingLabelKeys)
            },
            ExecuteLogic = ctx =>
            {
                var target = ctx.Runtime.FindTarget(ctx.ParamString("Target"));
                if (target != null)
                {
                    bool absolute = ctx.ParamString("Mode", "Add") == "To";
                    var start = target.Transform.Position;
                    var value = new Vector3D<float>(ctx.ParamFloat("X"), ctx.ParamFloat("Y"), ctx.ParamFloat("Z"));
                    var end = absolute ? value : start + value;
                    ctx.Runtime.StartPositionTween(target, start, end, ctx.ParamFloat("Duration", 1f), ctx.ParamString("Easing", "Linear"));
                }
                ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "Rotate", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeRotate", DescriptionKey = "NgNodeRotateDesc", CategoryKey = "NgCatActions",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[]
            {
                PRef("Target", "NgPTarget"),
                PFloat("X", "NgPX", 0f, -3600f, 3600f, 5f, "0.#"),
                PFloat("Y", "NgPY", 90f, -3600f, 3600f, 5f, "0.#"),
                PFloat("Z", "NgPZ", 0f, -3600f, 3600f, 5f, "0.#"),
                PFloat("Duration", "NgPDuration", 1f, 0f, 3600f, 0.1f, "0.##"),
                PEnum("Easing", "NgPEasing", "Linear", EasingOptions, EasingLabelKeys)
            },
            ExecuteLogic = ctx =>
            {
                var target = ctx.Runtime.FindTarget(ctx.ParamString("Target"));
                if (target != null)
                {
                    const float degToRad = MathF.PI / 180f;
                    var start = target.Transform.Rotation;
                    var euler = start.ToEulerAngles() * (180f / MathF.PI);
                    var endEuler = new Vector3D<float>(
                        (euler.X + ctx.ParamFloat("X")) * degToRad,
                        (euler.Y + ctx.ParamFloat("Y", 90f)) * degToRad,
                        (euler.Z + ctx.ParamFloat("Z")) * degToRad);
                    ctx.Runtime.StartRotationTween(target, start, endEuler.ToQuaternion(), ctx.ParamFloat("Duration", 1f), ctx.ParamString("Easing", "Linear"));
                }
                ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "ScaleTween", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeScaleTween", DescriptionKey = "NgNodeScaleTweenDesc", CategoryKey = "NgCatActions",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[]
            {
                PRef("Target", "NgPTarget"),
                PFloat("X", "NgPScaleX", 1f, 0.01f, 100f, 0.05f, "0.##"),
                PFloat("Y", "NgPScaleY", 1f, 0.01f, 100f, 0.05f, "0.##"),
                PFloat("Z", "NgPScaleZ", 1f, 0.01f, 100f, 0.05f, "0.##"),
                PFloat("Duration", "NgPDuration", 1f, 0f, 3600f, 0.1f, "0.##"),
                PEnum("Easing", "NgPEasing", "Linear", EasingOptions, EasingLabelKeys)
            },
            ExecuteLogic = ctx =>
            {
                var target = ctx.Runtime.FindTarget(ctx.ParamString("Target"));
                if (target != null)
                {
                    var start = target.Transform.Scale;
                    var factor = new Vector3D<float>(ctx.ParamFloat("X", 1f), ctx.ParamFloat("Y", 1f), ctx.ParamFloat("Z", 1f));
                    ctx.Runtime.StartScaleTween(target, start, start * factor, ctx.ParamFloat("Duration", 1f), ctx.ParamString("Easing", "Linear"));
                }
                ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "SetVisible", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeSetVisible", DescriptionKey = "NgNodeSetVisibleDesc", CategoryKey = "NgCatActions",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[]
            {
                PRef("Target", "NgPTarget"),
                PBool("Visible", "NgPVisible", true)
            },
            ExecuteLogic = ctx =>
            {
                var target = ctx.Runtime.FindTarget(ctx.ParamString("Target"));
                if (target != null)
                    ctx.Runtime.SetVisible(target, ctx.ParamBool("Visible", true));
                ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "SetColor", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeSetColor", DescriptionKey = "NgNodeSetColorDesc", CategoryKey = "NgCatActions",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[] { In("out", "NgPortOut", NodePortType.Exec) },
            Params = new[]
            {
                PRef("Target", "NgPTarget"),
                PFloat("R", "NgPRed", 1f, 0f, 1f, 0.02f),
                PFloat("G", "NgPGreen", 0.25f, 0f, 1f, 0.02f),
                PFloat("B", "NgPBlue", 0.2f, 0f, 1f, 0.02f)
            },
            ExecuteLogic = ctx =>
            {
                var target = ctx.Runtime.FindTarget(ctx.ParamString("Target"));
                if (target != null)
                    ctx.Runtime.SetColor(target, ctx.ParamFloat("R", 1f), ctx.ParamFloat("G", 0.25f), ctx.ParamFloat("B", 0.2f));
                ctx.FireExec("out");
            }
        });

        Add(new NodeDefinition
        {
            Type = "If", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeIf", DescriptionKey = "NgNodeIfDesc", CategoryKey = "NgCatFlow",
            Inputs = new[]
            {
                In("in", "NgPortIn", NodePortType.Exec),
                In("condition", "NgPortCondition", NodePortType.Bool, true)
            },
            Outputs = new[]
            {
                In("true", "NgPortTrue", NodePortType.Exec),
                In("false", "NgPortFalse", NodePortType.Exec)
            },
            Params = new[] { PBool("Condition", "NgPCondition", true) },
            ExecuteLogic = ctx =>
            {
                bool condition = ctx.Bool("condition", "Condition");
                ctx.FireExec(condition ? "true" : "false");
            }
        });

        Add(new NodeDefinition
        {
            Type = "Sequence", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeSequence", DescriptionKey = "NgNodeSequenceDesc", CategoryKey = "NgCatFlow",
            Inputs = new[] { In("in", "NgPortIn", NodePortType.Exec) },
            Outputs = new[]
            {
                In("a", "NgPortThenA", NodePortType.Exec),
                In("b", "NgPortThenB", NodePortType.Exec)
            },
            ExecuteLogic = ctx =>
            {
                ctx.FireExec("a");
                ctx.FireExec("b");
            }
        });

        Add(new NodeDefinition
        {
            Type = "Number", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeNumber", DescriptionKey = "NgNodeNumberDesc", CategoryKey = "NgCatData",
            Outputs = new[] { In("out", "NgPortValue", NodePortType.Number) },
            Params = new[] { PFloat("Value", "NgPValue", 0f, -100000f, 100000f, 0.1f) },
            EvaluateData = (ctx, _) => ctx.ParamFloat("Value")
        });

        Add(new NodeDefinition
        {
            Type = "Compare", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeCompare", DescriptionKey = "NgNodeCompareDesc", CategoryKey = "NgCatData",
            Inputs = new[]
            {
                In("a", "NgPortA", NodePortType.Number, true),
                In("b", "NgPortB", NodePortType.Number, true)
            },
            Outputs = new[] { In("out", "NgPortResult", NodePortType.Bool) },
            Params = new[]
            {
                PFloat("A", "NgPA", 0f, -100000f, 100000f, 0.1f),
                PEnum("Op", "NgPOp", ">", new[] { ">", "<", ">=", "<=", "==", "!=" }),
                PFloat("B", "NgPBlue", 0f, -100000f, 100000f, 0.1f)
            },
            EvaluateData = (ctx, _) =>
            {
                float a = ctx.Number("a", "A");
                float b = ctx.Number("b", "B");
                return ctx.ParamString("Op", ">") switch
                {
                    "<" => a < b,
                    ">=" => a >= b,
                    "<=" => a <= b,
                    "==" => MathF.Abs(a - b) < 1e-6f,
                    "!=" => MathF.Abs(a - b) >= 1e-6f,
                    _ => a > b
                };
            }
        });

        Add(new NodeDefinition
        {
            Type = "Random", Kind = NodeGraphKind.Logic,
            TitleKey = "NgNodeRandom", DescriptionKey = "NgNodeRandomDesc", CategoryKey = "NgCatData",
            Outputs = new[] { In("out", "NgPortValue", NodePortType.Number) },
            Params = new[]
            {
                PFloat("Min", "NgPMin", 0f, -100000f, 100000f, 0.1f),
                PFloat("Max", "NgPMax", 1f, -100000f, 100000f, 0.1f),
                PInt("Seed", "NgPSeed", 0, -100000, 100000)
            },
            EvaluateData = (ctx, _) =>
            {
                float min = ctx.ParamFloat("Min", 0f);
                float max = ctx.ParamFloat("Max", 1f);
                float unit = GraphMath.HashToUnit(ctx.ParamInt("Seed"), ctx.Runtime.TickCount);
                return min + (max - min) * unit;
            }
        });
    }
}

/// <summary>World-space bounds helper for graph items (uses the item's mesh + TRS).</summary>
public static class GraphGeometry
{
    public static Bounds3 GetWorldBounds(GraphItem item)
    {
        var mesh = item.Mesh;
        if (mesh == null || mesh.Vertices.Length == 0)
            return new Bounds3(item.Position, item.Position);

        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        var world = Matrix4X4.CreateScale(item.Scale) *
                    Matrix4X4.CreateFromQuaternion(item.Rotation) *
                    Matrix4X4.CreateTranslation(item.Position);
        foreach (var vertex in mesh.Vertices)
        {
            var p = Vector3D.Transform(vertex.Position, world);
            min = Vector3D.Min(min, p);
            max = Vector3D.Max(max, p);
        }
        return new Bounds3(min, max);
    }
}
