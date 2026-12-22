using System;
using System.Collections.Generic;
using System.Linq;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.Graph;

public sealed class GraphEvaluationResult
{
    public List<GraphItem> Items { get; } = new();
    public List<string> Errors { get; } = new();
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Pull-based evaluator for scene-building graphs: evaluates every Scene Output node and
/// collects the resulting scene items. Pure CPU code (no Avalonia / GL dependencies) so it is
/// unit-testable; cycles and unknown node types are reported as errors instead of throwing.
/// </summary>
public static class SceneGraphEvaluator
{
    public static GraphEvaluationResult Evaluate(GraphDocument? document)
    {
        var result = new GraphEvaluationResult();
        if (document == null)
            return result;

        var nodes = new Dictionary<string, GraphNodeData>();
        foreach (var node in document.Nodes)
            nodes[node.Id] = node;

        var incoming = new Dictionary<(string Node, string Port), GraphConnectionData>();
        foreach (var connection in document.Connections)
        {
            if (!nodes.ContainsKey(connection.ToNode) || !nodes.ContainsKey(connection.FromNode))
                continue;
            incoming[(connection.ToNode, connection.ToPort)] = connection;
        }

        var memo = new Dictionary<string, Dictionary<string, object?>>();
        var visiting = new HashSet<string>();

        void AddError(string key, params object?[] args)
        {
            string message = LocalizationService.Instance[key];
            if (args.Length > 0)
            {
                try { message = string.Format(message, args); }
                catch (FormatException) { /* keep raw template */ }
            }
            if (!result.Errors.Contains(message))
                result.Errors.Add(message);
        }

        string NodeTitle(string type)
        {
            var def = NodeRegistry.Find(type);
            return def == null ? type : LocalizationService.Instance[def.TitleKey];
        }

        Dictionary<string, object?> Eval(string nodeId)
        {
            if (memo.TryGetValue(nodeId, out var cached))
                return cached;
            if (!nodes.TryGetValue(nodeId, out var node))
                return new Dictionary<string, object?>();

            var def = NodeRegistry.Find(node.Type);
            if (def == null)
            {
                AddError("NgErrUnknownNode", node.Type);
                memo[nodeId] = new Dictionary<string, object?>();
                return memo[nodeId];
            }
            if (def.Kind != NodeGraphKind.Scene || def.EvaluateScene == null)
            {
                AddError("NgErrWrongKind", NodeTitle(node.Type));
                memo[nodeId] = new Dictionary<string, object?>();
                return memo[nodeId];
            }
            if (!visiting.Add(nodeId))
            {
                AddError("NgErrCycle", NodeTitle(node.Type));
                return new Dictionary<string, object?>();
            }

            try
            {
                object? GetInput(string portId)
                {
                    if (!incoming.TryGetValue((nodeId, portId), out var connection))
                        return null;
                    var outputs = Eval(connection.FromNode);
                    var sourceNode = nodes[connection.FromNode];
                    if (NodeRegistry.Find(sourceNode.Type) == null)
                        return null;
                    outputs.TryGetValue(connection.FromPort, out var value);
                    var targetPort = def.FindInput(portId);
                    if (targetPort?.Type == NodePortType.Items && value is GraphItem single)
                        return new List<GraphItem> { single };
                    return value;
                }

                var context = new SceneNodeContext { Node = node, GetInput = GetInput };
                var produced = def.EvaluateScene(context) ?? new Dictionary<string, object?>();
                memo[nodeId] = produced;
                return produced;
            }
            catch (Exception ex)
            {
                AddError("NgErrNodeFailed", NodeTitle(node.Type), ex.Message);
                memo[nodeId] = new Dictionary<string, object?>();
                return memo[nodeId];
            }
            finally
            {
                visiting.Remove(nodeId);
            }
        }

        bool hasOutput = false;
        foreach (var node in document.Nodes)
        {
            var def = NodeRegistry.Find(node.Type);
            if (def == null || def.Type != NodeRegistry.SceneOutputType)
                continue;
            hasOutput = true;
            var outputs = Eval(node.Id);
            if (outputs.TryGetValue("items", out var value) && value is List<GraphItem> list)
                result.Items.AddRange(list);
        }

        if (!hasOutput)
            AddError("NgErrNoOutput");

        return result;
    }
}
