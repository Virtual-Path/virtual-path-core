using System;
using System.Collections.Generic;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>
/// Replaces the whole scene as a single undoable step (generate / clear scene).
/// Snapshots are stored as detached clones and re-cloned on every apply so the
/// scene can be disposed and rebuilt safely. Optional lighting snapshots keep
/// generated lighting rigs (key, fills, ambient) across undo / redo.
/// </summary>
public sealed class ReplaceSceneCommand : IUndoableCommand
{
    private readonly SceneService _sceneService;
    private readonly SceneObjectViewModel[] _before;
    private readonly SceneObjectViewModel[] _after;
    private readonly Action? _afterApplied;
    private readonly LightingData? _beforeLighting;
    private readonly LightingData? _afterLighting;

    public string Description { get; }

    public ReplaceSceneCommand(SceneService sceneService, string description,
        IEnumerable<SceneObjectViewModel> before, IEnumerable<SceneObjectViewModel> after,
        Action? afterApplied = null, LightingData? beforeLighting = null, LightingData? afterLighting = null)
    {
        _sceneService = sceneService;
        Description = description;
        _before = CloneAll(before);
        _after = CloneAll(after);
        _afterApplied = afterApplied;
        _beforeLighting = beforeLighting == null ? null : CloneLighting(beforeLighting);
        _afterLighting = afterLighting == null ? null : CloneLighting(afterLighting);
    }

    public static LightingData CloneLighting(LightingData source)
    {
        var clone = new LightingData();
        clone.Ambient.Intensity = source.Ambient.Intensity;
        clone.Ambient.Color = source.Ambient.Color;
        clone.DirectionalLight = source.DirectionalLight?.Clone() as DirectionalLight;
        foreach (var point in source.PointLights)
        {
            if (point.Clone() is PointLight copy) clone.PointLights.Add(copy);
        }
        foreach (var spot in source.SpotLights)
        {
            if (spot.Clone() is SpotLight copy) clone.SpotLights.Add(copy);
        }
        return clone;
    }

    private static void ApplyLighting(SceneService sceneService, LightingData snapshot)
    {
        var target = sceneService.Scene.Lighting;
        target.Ambient.Intensity = snapshot.Ambient.Intensity;
        target.Ambient.Color = snapshot.Ambient.Color;
        target.DirectionalLight = snapshot.DirectionalLight?.Clone() as DirectionalLight;
        target.PointLights.Clear();
        foreach (var point in snapshot.PointLights)
        {
            if (point.Clone() is PointLight copy) target.PointLights.Add(copy);
        }
        target.SpotLights.Clear();
        foreach (var spot in snapshot.SpotLights)
        {
            if (spot.Clone() is SpotLight copy) target.SpotLights.Add(copy);
        }
    }

    private static SceneObjectViewModel[] CloneAll(IEnumerable<SceneObjectViewModel> roots)
    {
        var list = new List<SceneObjectViewModel>();
        foreach (var root in roots)
        {
            var clone = root.Clone();
            CopyNames(root, clone);
            list.Add(clone);
        }
        return list.ToArray();
    }

    private static void CopyNames(SceneObjectViewModel source, SceneObjectViewModel clone)
    {
        clone.Name = source.Name;
        for (int i = 0; i < source.Children.Count && i < clone.Children.Count; i++)
            CopyNames(source.Children[i], clone.Children[i]);
    }

    public void Execute() => Apply(_after, _afterLighting);

    public void Undo() => Apply(_before, _beforeLighting);

    private void Apply(SceneObjectViewModel[] snapshot, LightingData? lighting)
    {
        bool wasRecording = UndoRedoManager.Instance.RecordingEnabled;
        UndoRedoManager.Instance.RecordingEnabled = false;
        try
        {
            _sceneService.Clear();
            foreach (var template in snapshot)
            {
                var clone = template.Clone();
                CopyNames(template, clone);
                _sceneService.AddExisting(clone);
            }
            if (lighting != null)
                ApplyLighting(_sceneService, lighting);
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
        }
        _afterApplied?.Invoke();
    }
}
