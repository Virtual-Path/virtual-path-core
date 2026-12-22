using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace VirtualPathCore.Models;

public enum NodeGraphKind
{
    /// <summary>Procedural scene-building graph (geometry → transforms → arrays → scene output).</summary>
    Scene,

    /// <summary>Event/flow visual script driving objects while the timeline plays.</summary>
    Logic
}

/// <summary>Serializable node graph document stored in the project file.</summary>
public sealed class GraphDocument
{
    public int Version { get; set; } = 1;
    public List<GraphNodeData> Nodes { get; set; } = new();
    public List<GraphConnectionData> Connections { get; set; } = new();

    /// <summary>Optional visual group frames (titled boxes behind nodes; purely organisational).</summary>
    public List<GraphGroupData> Groups { get; set; } = new();

    public GraphDocument Clone()
    {
        var clone = new GraphDocument { Version = Version };
        foreach (var node in Nodes)
            clone.Nodes.Add(node.Clone());
        foreach (var connection in Connections)
            clone.Connections.Add(connection.Clone());
        foreach (var group in Groups)
            clone.Groups.Add(group.Clone());
        return clone;
    }

    public GraphNodeData? FindNode(string? id)
        => id == null ? null : Nodes.FirstOrDefault(n => n.Id == id);

    public GraphGroupData? FindGroup(string? id)
        => id == null ? null : Groups.FirstOrDefault(g => g.Id == id);
}

/// <summary>A titled frame that groups nodes visually on the canvas (moves its contained nodes with it).</summary>
public sealed class GraphGroupData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Group";
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; } = 320;
    public double Height { get; set; } = 200;

    public GraphGroupData Clone() => new()
    {
        Id = Id,
        Title = Title,
        X = X,
        Y = Y,
        Width = Width,
        Height = Height
    };
}

/// <summary>One node instance: type key, canvas position and invariant-culture parameter strings.</summary>
public sealed class GraphNodeData
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "";
    public double X { get; set; }
    public double Y { get; set; }
    public Dictionary<string, string> Parameters { get; set; } = new();

    public GraphNodeData Clone()
    {
        var clone = new GraphNodeData
        {
            Id = Id,
            Type = Type,
            X = X,
            Y = Y,
            Parameters = new Dictionary<string, string>(Parameters)
        };
        return clone;
    }

    public float GetFloat(string key, float fallback = 0f)
        => Parameters.TryGetValue(key, out var raw) &&
           float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out float value)
            ? value
            : fallback;

    public int GetInt(string key, int fallback = 0)
        => Parameters.TryGetValue(key, out var raw) &&
           int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value)
            ? value
            : fallback;

    public bool GetBool(string key, bool fallback = false)
        => Parameters.TryGetValue(key, out var raw) && bool.TryParse(raw, out bool value) ? value : fallback;

    public string GetString(string key, string fallback = "")
        => Parameters.TryGetValue(key, out var raw) ? raw : fallback;

    public void SetFloat(string key, float value)
        => Parameters[key] = value.ToString("R", CultureInfo.InvariantCulture);

    public void SetInt(string key, int value)
        => Parameters[key] = value.ToString(CultureInfo.InvariantCulture);

    public void SetBool(string key, bool value)
        => Parameters[key] = value ? "true" : "false";

    public void SetString(string key, string value)
        => Parameters[key] = value ?? "";
}

/// <summary>Directed connection from an output port to an input port.</summary>
public sealed class GraphConnectionData
{
    public string FromNode { get; set; } = "";
    public string FromPort { get; set; } = "";
    public string ToNode { get; set; } = "";
    public string ToPort { get; set; } = "";

    public GraphConnectionData Clone() => new()
    {
        FromNode = FromNode,
        FromPort = FromPort,
        ToNode = ToNode,
        ToPort = ToPort
    };
}
