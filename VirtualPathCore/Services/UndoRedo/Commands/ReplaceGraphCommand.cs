using VirtualPathCore.Models;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>
/// Snapshot-based undo step for node graph edits. Consecutive edits that share a merge key
/// (e.g. typing / stepping one parameter) merge into a single undo entry.
/// </summary>
public sealed class ReplaceGraphCommand : IMergeableCommand
{
    private readonly MainViewModel _viewModel;
    private readonly NodeGraphKind _kind;
    private readonly GraphDocument _before;
    private GraphDocument _after;
    private readonly string? _mergeKey;

    public string Description { get; }
    public string MergeKey => _mergeKey ?? $"graph:{_kind}:{GetHashCode()}";

    public ReplaceGraphCommand(MainViewModel viewModel, NodeGraphKind kind,
        GraphDocument before, GraphDocument after, string description, string? mergeKey = null)
    {
        _viewModel = viewModel;
        _kind = kind;
        _before = before.Clone();
        _after = after.Clone();
        Description = description;
        _mergeKey = mergeKey;
    }

    public void Execute() => _viewModel.ApplyGraphDocument(_kind, _after.Clone(), fromUndo: false);

    public void Undo() => _viewModel.ApplyGraphDocument(_kind, _before.Clone(), fromUndo: true);

    public bool TryMerge(IUndoableCommand next)
    {
        if (next is not ReplaceGraphCommand command || _mergeKey == null || command._mergeKey != _mergeKey || command._kind != _kind)
            return false;
        _after = command._after.Clone();
        return true;
    }
}
