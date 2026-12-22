using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.Graph;

/// <summary>
/// Deterministic runtime for logic (visual script) graphs. Events (On Start / On Tick / On Time)
/// walk Exec connections; actions move/rotate/scale/colour objects through tweens or instantly.
/// Every touched object's initial state is recorded so <see cref="Stop"/> restores the scene.
/// </summary>
public sealed class VisualScriptRuntime
{
    private enum TweenKind
    {
        Position,
        Rotation,
        Scale
    }

    private sealed class TweenState
    {
        public SceneObject Target = null!;
        public TweenKind Kind;
        public double StartTime;
        public double Duration;
        public EasingMode Easing;
        public Vector3D<float> StartVector;
        public Vector3D<float> EndVector;
        public Quaternion<float> StartRotation;
        public Quaternion<float> EndRotation;
    }

    private readonly record struct ObjectSnapshot(
        Vector3D<float> Position, Quaternion<float> Rotation, Vector3D<float> Scale, Vector4D<float>? Albedo, bool Active);

    private readonly SceneService _scene;
    private GraphDocument _document = new();
    private readonly HashSet<string> _targetNames = new(StringComparer.Ordinal);
    private readonly HashSet<string> _firedEvents = new();
    private readonly Dictionary<SceneObject, ObjectSnapshot> _initial = new();
    private readonly List<TweenState> _tweens = new();
    private readonly HashSet<string> _visitingData = new();
    private readonly Dictionary<(string Node, string Port), object?> _tickMemo = new();

    public VisualScriptRuntime(SceneService scene)
    {
        _scene = scene;
    }

    public bool HasLogic => _document.Nodes.Count > 0;
    public bool IsActive { get; private set; }
    public bool IsPaused { get; private set; }
    public bool IsAdvancing => IsActive && !IsPaused;
    public double Time { get; private set; }
    public int TickCount { get; private set; }
    public float LastDelta { get; private set; }
    public int ActiveTweenCount => _tweens.Count;

    /// <summary>Bind the runtime to a logic graph snapshot (cloned, so later edits don't race playback).</summary>
    public void Configure(GraphDocument? document)
    {
        _document = document?.Clone() ?? new GraphDocument();
        _targetNames.Clear();
        foreach (var node in _document.Nodes)
        {
            string target = node.GetString("Target");
            if (!string.IsNullOrWhiteSpace(target))
                _targetNames.Add(target);
        }
    }

    /// <summary>True when this object may be moved / recoloured / hidden by the script (keep it unbatched).</summary>
    public bool MayAffect(SceneObject obj) => _targetNames.Contains(obj.Name);

    public void Play()
    {
        if (!HasLogic)
            return;
        if (IsActive)
        {
            IsPaused = false;
            return;
        }

        ResetSceneState();
        Time = 0;
        TickCount = 0;
        LastDelta = 0f;
        _firedEvents.Clear();
        _tweens.Clear();
        _tickMemo.Clear();
        _visitingData.Clear();
        IsActive = true;
        IsPaused = false;

        foreach (var node in _document.Nodes)
        {
            if (NodeRegistry.Find(node.Type)?.Type == "OnStart")
                ExecuteFlowNode(node.Id, 0);
        }
    }

    public void Pause()
    {
        if (IsActive)
            IsPaused = true;
    }

    /// <summary>Stop playback and restore every touched object to its pre-play state.</summary>
    public void Stop()
    {
        IsActive = false;
        IsPaused = false;
        ResetSceneState();
        Time = 0;
        TickCount = 0;
        LastDelta = 0f;
        _tweens.Clear();
        _firedEvents.Clear();
        _tickMemo.Clear();
    }

    /// <summary>Advance the script by one frame. Returns true when the scene changed (needs another frame).</summary>
    public bool Tick(double deltaSeconds)
    {
        if (!IsAdvancing)
            return false;

        float dt = (float)Math.Max(0.0, deltaSeconds);
        LastDelta = dt;
        Time += dt;
        TickCount++;
        _tickMemo.Clear();
        _visitingData.Clear();

        bool changed = false;

        for (int i = _tweens.Count - 1; i >= 0; i--)
        {
            var tween = _tweens[i];
            double raw = tween.Duration <= 1e-6 ? 1.0 : (Time - tween.StartTime) / tween.Duration;
            float t = (float)Math.Clamp(raw, 0.0, 1.0);
            float eased = AnimationService.ApplyEasing(tween.Easing, t);
            ApplyTween(tween, eased);
            changed = true;
            if (raw >= 1.0)
                _tweens.RemoveAt(i);
        }

        bool onTickFlow = false;
        foreach (var node in _document.Nodes)
        {
            if (NodeRegistry.Find(node.Type)?.Type != "OnTick")
                continue;
            if (_document.Connections.Any(c => c.FromNode == node.Id))
                onTickFlow = true;
            ExecuteFlowNode(node.Id, 0);
        }
        if (onTickFlow)
            changed = true;

        foreach (var node in _document.Nodes)
        {
            if (NodeRegistry.Find(node.Type)?.Type == "OnTime")
                ExecuteFlowNode(node.Id, 0);
        }

        return changed;
    }

    public bool MarkEventFired(string nodeId) => _firedEvents.Add(nodeId);

    public SceneObject? FindTarget(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        foreach (var root in _scene.SceneObjects)
        {
            var found = FindRecursive(root.SceneObject, name);
            if (found != null)
                return found;
        }
        return null;
    }

    private static SceneObject? FindRecursive(SceneObject obj, string name)
    {
        if (obj.Name == name)
            return obj;
        foreach (var child in obj.Children)
        {
            var found = FindRecursive(child, name);
            if (found != null)
                return found;
        }
        return null;
    }

    // ---------- actions called by node executors ----------

    public void StartPositionTween(SceneObject target, Vector3D<float> from, Vector3D<float> to, float duration, string easing)
    {
        EnsureInitial(target);
        RemoveTweens(target, TweenKind.Position);
        if (duration <= 1e-4f)
        {
            target.Transform.Position = to;
            return;
        }
        target.Transform.Position = from;
        _tweens.Add(new TweenState
        {
            Target = target, Kind = TweenKind.Position, StartTime = Time, Duration = duration,
            Easing = ParseEasing(easing), StartVector = from, EndVector = to
        });
    }

    public void StartRotationTween(SceneObject target, Quaternion<float> from, Quaternion<float> to, float duration, string easing)
    {
        EnsureInitial(target);
        RemoveTweens(target, TweenKind.Rotation);
        if (duration <= 1e-4f)
        {
            target.Transform.Rotation = to;
            return;
        }
        target.Transform.Rotation = from;
        _tweens.Add(new TweenState
        {
            Target = target, Kind = TweenKind.Rotation, StartTime = Time, Duration = duration,
            Easing = ParseEasing(easing), StartRotation = from, EndRotation = to
        });
    }

    public void StartScaleTween(SceneObject target, Vector3D<float> from, Vector3D<float> to, float duration, string easing)
    {
        EnsureInitial(target);
        RemoveTweens(target, TweenKind.Scale);
        if (duration <= 1e-4f)
        {
            target.Transform.Scale = to;
            return;
        }
        target.Transform.Scale = from;
        _tweens.Add(new TweenState
        {
            Target = target, Kind = TweenKind.Scale, StartTime = Time, Duration = duration,
            Easing = ParseEasing(easing), StartVector = from, EndVector = to
        });
    }

    public void SetVisible(SceneObject target, bool visible)
    {
        EnsureInitial(target);
        target.Active = visible;
    }

    public void SetColor(SceneObject target, float r, float g, float b)
    {
        EnsureInitial(target);
        if (target.Material == null)
            return;
        var albedo = target.Material.Albedo;
        target.Material.Albedo = new Vector4D<float>(
            Math.Clamp(r, 0f, 1f), Math.Clamp(g, 0f, 1f), Math.Clamp(b, 0f, 1f), albedo.W);
    }

    // ---------- internals ----------

    private void EnsureInitial(SceneObject target)
    {
        if (_initial.ContainsKey(target))
            return;
        _initial[target] = new ObjectSnapshot(
            target.Transform.Position, target.Transform.Rotation, target.Transform.Scale,
            target.Material?.Albedo, target.Active);
    }

    private void ResetSceneState()
    {
        foreach (var pair in _initial)
        {
            var transform = pair.Key.Transform;
            transform.Position = pair.Value.Position;
            transform.Rotation = pair.Value.Rotation;
            transform.Scale = pair.Value.Scale;
            if (pair.Key.Material != null && pair.Value.Albedo.HasValue)
                pair.Key.Material.Albedo = pair.Value.Albedo.Value;
            pair.Key.Active = pair.Value.Active;
        }
        _initial.Clear();
    }

    private void RemoveTweens(SceneObject target, TweenKind kind)
        => _tweens.RemoveAll(t => ReferenceEquals(t.Target, target) && t.Kind == kind);

    private static EasingMode ParseEasing(string value)
        => Enum.TryParse<EasingMode>(value, ignoreCase: true, out var easing) ? easing : EasingMode.Linear;

    private static void ApplyTween(TweenState tween, float eased)
    {
        switch (tween.Kind)
        {
            case TweenKind.Position:
                tween.Target.Transform.Position = GraphMath.Lerp(tween.StartVector, tween.EndVector, eased);
                break;
            case TweenKind.Rotation:
                tween.Target.Transform.Rotation = GraphMath.Slerp(tween.StartRotation, tween.EndRotation, eased);
                break;
            case TweenKind.Scale:
                tween.Target.Transform.Scale = GraphMath.Lerp(tween.StartVector, tween.EndVector, eased);
                break;
        }
    }

    private void ExecuteFlowNode(string nodeId, int depth)
    {
        if (depth > 64)
            return;
        var node = _document.FindNode(nodeId);
        if (node == null)
            return;
        var def = NodeRegistry.Find(node.Type);
        if (def?.ExecuteLogic == null)
            return;

        var context = new LogicNodeContext
        {
            Node = node,
            Runtime = this,
            GetInput = port => ResolveInput(node, port, depth + 1),
            FireExec = port => FireExec(nodeId, port, depth + 1)
        };
        def.ExecuteLogic(context);
    }

    private void FireExec(string fromNodeId, string fromPort, int depth)
    {
        if (depth > 64)
            return;
        foreach (var connection in _document.Connections)
        {
            if (connection.FromNode == fromNodeId && connection.FromPort == fromPort)
                ExecuteFlowNode(connection.ToNode, depth + 1);
        }
    }

    private object? ResolveInput(GraphNodeData consumer, string portId, int depth)
    {
        if (depth > 64)
            return null;
        foreach (var connection in _document.Connections)
        {
            if (connection.ToNode == consumer.Id && connection.ToPort == portId)
                return ResolveData(connection.FromNode, connection.FromPort, depth + 1);
        }
        return null;
    }

    private object? ResolveData(string nodeId, string portId, int depth)
    {
        if (depth > 64)
            return null;
        var key = (nodeId, portId);
        if (_tickMemo.TryGetValue(key, out var cached))
            return cached;
        string visitKey = nodeId + ":" + portId;
        if (!_visitingData.Add(visitKey))
            return null;
        try
        {
            var node = _document.FindNode(nodeId);
            if (node == null)
                return null;
            var def = NodeRegistry.Find(node.Type);
            if (def?.EvaluateData == null)
                return null;
            var context = new LogicNodeContext
            {
                Node = node,
                Runtime = this,
                GetInput = port => ResolveInput(node, port, depth + 1),
                FireExec = _ => { }
            };
            var value = def.EvaluateData(context, portId);
            _tickMemo[key] = value;
            return value;
        }
        finally
        {
            _visitingData.Remove(visitKey);
        }
    }
}
