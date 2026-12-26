using System;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>
/// Snapshot-based undo step for plant hierarchy edits (tree operations, station inspector edits, scenario
/// import). The whole <see cref="PlantLayout"/> and the optional Scenario v1 export template are captured
/// before/after; applying a snapshot rebuilds the plant explorer tree and re-selects the node with the
/// recorded id. Consecutive edits that share a merge key (e.g. stepping one numeric inspector field) merge
/// into a single undo entry.
/// </summary>
public sealed class PlantChangeCommand : IMergeableCommand
{
    private readonly PlantEditorViewModel _editor;
    private readonly string _description;
    private readonly string _mergeKey;
    private PlantLayout? _before;
    private PlantLayout? _after;
    private readonly string? _selectionBefore;
    private string? _selectionAfter;
    private ScenarioV1? _templateBefore;
    private ScenarioV1? _templateAfter;

    public PlantChangeCommand(
        PlantEditorViewModel editor,
        string description,
        PlantLayout? before,
        PlantLayout? after,
        string? selectionBefore,
        string? selectionAfter,
        string? mergeKey = null,
        ScenarioV1? templateBefore = null,
        ScenarioV1? templateAfter = null)
    {
        _editor = editor ?? throw new ArgumentNullException(nameof(editor));
        _description = description;
        _before = before?.Clone();
        _after = after?.Clone();
        _selectionBefore = selectionBefore;
        _selectionAfter = selectionAfter;
        _mergeKey = mergeKey ?? Guid.NewGuid().ToString("N");
        _templateBefore = templateBefore?.Clone();
        _templateAfter = templateAfter?.Clone();
    }

    public string Description => _description;

    public string MergeKey => _mergeKey;

    public void Execute() => _editor.ApplyPlantSnapshot(_after, _selectionAfter, _templateAfter);

    public void Undo() => _editor.ApplyPlantSnapshot(_before, _selectionBefore, _templateBefore);

    public bool TryMerge(IUndoableCommand next)
    {
        if (next is not PlantChangeCommand command
            || !ReferenceEquals(command._editor, _editor)
            || command._mergeKey != _mergeKey)
            return false;

        _after = command._after?.Clone();
        _selectionAfter = command._selectionAfter;
        _templateAfter = command._templateAfter?.Clone();
        return true;
    }
}
