namespace VirtualPathCore.Services.UndoRedo;

public interface IUndoableCommand
{
    string Description { get; }
    void Execute();
    void Undo();
}

/// <summary>
/// Commands that can absorb a follow-up change to the same target, so dragging a
/// slider does not create one undo entry per pixel.
/// </summary>
public interface IMergeableCommand : IUndoableCommand
{
    string MergeKey { get; }
    bool TryMerge(IUndoableCommand next);
}
