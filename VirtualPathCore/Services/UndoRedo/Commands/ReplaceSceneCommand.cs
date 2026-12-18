using System;
using System.Collections.Generic;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>
/// Replaces the whole scene as a single undoable step (generate / clear scene).
/// Snapshots are stored as detached clones and re-cloned on every apply so the
/// scene can be disposed and rebuilt safely.
/// </summary>
public sealed class ReplaceSceneCommand : IUndoableCommand
{
    private readonly SceneService _sceneService;
    private readonly SceneObjectViewModel[] _before;
    private readonly SceneObjectViewModel[] _after;
    private readonly Action? _afterApplied;

    public string Description { get; }

    public ReplaceSceneCommand(SceneService sceneService, string description,
        IEnumerable<SceneObjectViewModel> before, IEnumerable<SceneObjectViewModel> after, Action? afterApplied = null)
    {
        _sceneService = sceneService;
        Description = description;
        _before = CloneAll(before);
        _after = CloneAll(after);
        _afterApplied = afterApplied;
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

    public void Execute() => Apply(_after);

    public void Undo() => Apply(_before);

    private void Apply(SceneObjectViewModel[] snapshot)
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
        }
        finally
        {
            UndoRedoManager.Instance.RecordingEnabled = wasRecording;
        }
        _afterApplied?.Invoke();
    }
}
