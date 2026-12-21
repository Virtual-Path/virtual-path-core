using System.Collections.Generic;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>Runs several undoable commands as a single undo/redo step.</summary>
public sealed class CompositeCommand : IUndoableCommand
{
    private readonly IReadOnlyList<IUndoableCommand> _commands;

    public string Description { get; }

    public CompositeCommand(string description, IReadOnlyList<IUndoableCommand> commands)
    {
        Description = description;
        _commands = commands;
    }

    public void Execute()
    {
        foreach (var command in _commands)
            command.Execute();
    }

    public void Undo()
    {
        for (int i = _commands.Count - 1; i >= 0; i--)
            _commands[i].Undo();
    }
}
