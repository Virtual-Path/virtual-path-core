using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtualPathCore.Services.UndoRedo;

public class UndoRedoManager
{
    private static readonly UndoRedoManager _instance = new();
    public static UndoRedoManager Instance => _instance;

    private readonly Stack<IUndoableCommand> _undoStack = new();
    private readonly Stack<IUndoableCommand> _redoStack = new();
    private const int MaxUndoLevels = 100;
    private DateTime _lastRecordUtc = DateTime.MinValue;

    /// <summary>
    /// When false, view-model property changes are not recorded. UI code enables
    /// this; headless scene builders and project loading keep it disabled.
    /// </summary>
    public bool RecordingEnabled { get; set; }

    public bool CanUndo => _undoStack.Count > 0;
    public bool CanRedo => _redoStack.Count > 0;

    public event Action? StateChanged;

    public void Execute(IUndoableCommand command)
    {
        command.Execute();
        _undoStack.Push(command);
        _redoStack.Clear();
        _lastRecordUtc = DateTime.UtcNow;
        TrimStacks();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Push a command that has already been applied by the caller. Consecutive
    /// changes to the same object/property within a short window are merged.
    /// </summary>
    public void Record(IUndoableCommand command)
    {
        if (!RecordingEnabled)
            return;

        var now = DateTime.UtcNow;
        if (_undoStack.Count > 0
            && _undoStack.Peek() is IMergeableCommand previous
            && previous.MergeKey == (command as IMergeableCommand)?.MergeKey
            && now - _lastRecordUtc < TimeSpan.FromMilliseconds(800)
            && previous.TryMerge(command))
        {
            _lastRecordUtc = now;
            _redoStack.Clear();
            StateChanged?.Invoke();
            return;
        }

        _undoStack.Push(command);
        _redoStack.Clear();
        _lastRecordUtc = now;
        TrimStacks();
        StateChanged?.Invoke();
    }

    public void Undo()
    {
        if (_undoStack.Count == 0) return;
        var command = _undoStack.Pop();
        command.Undo();
        _redoStack.Push(command);
        _lastRecordUtc = DateTime.MinValue;
        StateChanged?.Invoke();
    }

    public void Redo()
    {
        if (_redoStack.Count == 0) return;
        var command = _redoStack.Pop();
        command.Execute();
        _undoStack.Push(command);
        _lastRecordUtc = DateTime.MinValue;
        StateChanged?.Invoke();
    }

    public void Clear()
    {
        _undoStack.Clear();
        _redoStack.Clear();
        _lastRecordUtc = DateTime.MinValue;
        StateChanged?.Invoke();
    }

    private void TrimStacks()
    {
        if (_undoStack.Count <= MaxUndoLevels)
            return;

        // ToArray() is top-to-bottom. Keep the newest MaxUndoLevels and push
        // them back oldest-to-newest so Undo still returns the most recent item.
        var keep = _undoStack.ToArray().Take(MaxUndoLevels).Reverse().ToArray();
        _undoStack.Clear();
        foreach (var command in keep)
            _undoStack.Push(command);
    }
}
