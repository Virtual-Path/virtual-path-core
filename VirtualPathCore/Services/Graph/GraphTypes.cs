using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.Graph;

/// <summary>Data type carried by a node port.</summary>
public enum NodePortType
{
    Exec,
    Number,
    Bool,
    Color,
    Vector3,
    Item,
    Items
}

/// <summary>Editor kind used to render a node parameter in the node inspector.</summary>
public enum NodeParamKind
{
    Float,
    Int,
    Bool,
    Enum,
    SceneObjectRef
}

public sealed record NodePort(string Id, string LabelKey, NodePortType Type, bool Optional = false);

public sealed record NodeParamDef(
    string Id,
    string LabelKey,
    NodeParamKind Kind,
    string DefaultValue,
    float Min = float.NegativeInfinity,
    float Max = float.PositiveInfinity,
    float Step = 0.1f,
    string Format = "0.##",
    string[]? Options = null,
    string[]? OptionLabelKeys = null);

/// <summary>A scene item produced by the scene graph evaluator.</summary>
public sealed class GraphItem
{
    public string Name { get; set; } = "Object";
    public MeshData Mesh { get; set; } = null!;
    public Material Material { get; set; } = new();
    public Vector3D<float> Position { get; set; }
    public Quaternion<float> Rotation { get; set; } = Quaternion<float>.Identity;
    public Vector3D<float> Scale { get; set; } = Vector3D<float>.One;
    public ParametricPrimitive? Parametric { get; set; }

    public GraphItem Clone() => new()
    {
        Name = Name,
        Mesh = Mesh,
        Material = Material.Clone(),
        Position = Position,
        Rotation = Rotation,
        Scale = Scale,
        Parametric = Parametric?.Clone()
    };
}

/// <summary>Evaluation context passed to scene graph node executors.</summary>
public sealed class SceneNodeContext
{
    public required GraphNodeData Node { get; init; }
    public required Func<string, object?> GetInput { get; init; }

    public float Float(string id, float fallback = 0f) => Node.GetFloat(id, fallback);
    public int Int(string id, int fallback = 0) => Node.GetInt(id, fallback);
    public bool Bool(string id, bool fallback = false) => Node.GetBool(id, fallback);
    public string Str(string id, string fallback = "") => Node.GetString(id, fallback);

    public GraphItem? InputItem(string portId) => GetInput(portId) as GraphItem;

    public List<GraphItem> InputItems(string portId)
    {
        var value = GetInput(portId);
        return value switch
        {
            List<GraphItem> list => list,
            GraphItem item => new List<GraphItem> { item },
            _ => new List<GraphItem>()
        };
    }
}

/// <summary>Execution context for event/flow nodes in the logic graph.</summary>
public sealed class LogicNodeContext
{
    public required GraphNodeData Node { get; init; }
    public required VisualScriptRuntime Runtime { get; init; }
    public required Func<string, object?> GetInput { get; init; }
    public required Action<string> FireExec { get; init; }

    public float ParamFloat(string id, float fallback = 0f) => Node.GetFloat(id, fallback);
    public int ParamInt(string id, int fallback = 0) => Node.GetInt(id, fallback);
    public bool ParamBool(string id, bool fallback = false) => Node.GetBool(id, fallback);
    public string ParamString(string id, string fallback = "") => Node.GetString(id, fallback);

    /// <summary>Resolve a Number input port, falling back to a parameter when unconnected.</summary>
    public float Number(string portId, string fallbackParamId)
    {
        var value = GetInput(portId);
        return value switch
        {
            float f => f,
            int i => i,
            double d => (float)d,
            _ => Node.GetFloat(fallbackParamId)
        };
    }

    /// <summary>Resolve a Bool input port, falling back to a parameter when unconnected.</summary>
    public bool Bool(string portId, string fallbackParamId)
    {
        var value = GetInput(portId);
        return value is bool b ? b : Node.GetBool(fallbackParamId);
    }
}

public sealed class NodeDefinition
{
    public string Type { get; init; } = "";
    public NodeGraphKind Kind { get; init; }
    public string TitleKey { get; init; } = "";
    public string DescriptionKey { get; init; } = "";
    public string CategoryKey { get; init; } = "";
    public NodePort[] Inputs { get; init; } = Array.Empty<NodePort>();
    public NodePort[] Outputs { get; init; } = Array.Empty<NodePort>();
    public NodeParamDef[] Params { get; init; } = Array.Empty<NodeParamDef>();

    /// <summary>Scene graph evaluator: returns output port id → value.</summary>
    public Func<SceneNodeContext, Dictionary<string, object?>>? EvaluateScene { get; init; }

    /// <summary>Logic flow node (event / action / flow control) executor.</summary>
    public Action<LogicNodeContext>? ExecuteLogic { get; init; }

    /// <summary>Logic data node: returns the value of an output port.</summary>
    public Func<LogicNodeContext, string, object?>? EvaluateData { get; init; }

    public NodePort? FindInput(string id) => Array.Find(Inputs, p => p.Id == id);
    public NodePort? FindOutput(string id) => Array.Find(Outputs, p => p.Id == id);
    public NodeParamDef? FindParam(string id) => Array.Find(Params, p => p.Id == id);
}

/// <summary>Small math helpers shared by graph evaluators and the runtime.</summary>
public static class GraphMath
{
    public static Vector3D<float> Lerp(Vector3D<float> a, Vector3D<float> b, float t)
        => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);

    public static Quaternion<float> Slerp(Quaternion<float> a, Quaternion<float> b, float t)
    {
        float dot = a.X * b.X + a.Y * b.Y + a.Z * b.Z + a.W * b.W;
        if (dot < 0f)
        {
            b = new Quaternion<float>(-b.X, -b.Y, -b.Z, -b.W);
            dot = -dot;
        }
        if (dot > 0.9995f)
        {
            var n = new Quaternion<float>(
                a.X + (b.X - a.X) * t,
                a.Y + (b.Y - a.Y) * t,
                a.Z + (b.Z - a.Z) * t,
                a.W + (b.W - a.W) * t);
            return Normalize(n);
        }
        float theta0 = MathF.Acos(Math.Clamp(dot, -1f, 1f));
        float theta = theta0 * t;
        float sinTheta = MathF.Sin(theta);
        float sinTheta0 = MathF.Sin(theta0);
        float s0 = MathF.Cos(theta) - dot * sinTheta / sinTheta0;
        float s1 = sinTheta / sinTheta0;
        return new Quaternion<float>(
            a.X * s0 + b.X * s1,
            a.Y * s0 + b.Y * s1,
            a.Z * s0 + b.Z * s1,
            a.W * s0 + b.W * s1);
    }

    public static Quaternion<float> Normalize(Quaternion<float> q)
    {
        float len = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
        return len > 1e-8f
            ? new Quaternion<float>(q.X / len, q.Y / len, q.Z / len, q.W / len)
            : Quaternion<float>.Identity;
    }

    /// <summary>Deterministic unit value in [0, 1) from a seed and tick/index counter.</summary>
    public static float HashToUnit(int seed, int counter)
    {
        unchecked
        {
            ulong z = (ulong)(uint)seed * 0x9E3779B97F4A7C15UL + (ulong)(uint)counter * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            z ^= z >> 31;
            return (float)((z >> 40) / (double)(1 << 24));
        }
    }
}
