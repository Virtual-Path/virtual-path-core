using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;

namespace VirtualPathCore.Services.UndoRedo.Commands;

/// <summary>
/// Replaces a parametric primitive's parameters and regenerated mesh as one undo step.
/// The old GPU mesh handle is dropped; the renderer disposes it when it detects that
/// the CPU blueprint instance changed.
/// </summary>
public sealed class ParametricChangeCommand : IUndoableCommand
{
    private readonly SceneObject _target;
    private readonly ParametricPrimitive _oldParams;
    private readonly ParametricPrimitive _newParams;
    private readonly MeshData _oldMesh;
    private readonly MeshData _newMesh;

    public string Description => $"Edit parameters of {_target.Name}";

    public ParametricChangeCommand(SceneObject target,
        ParametricPrimitive oldParams, ParametricPrimitive newParams, MeshData oldMesh, MeshData newMesh)
    {
        _target = target;
        _oldParams = oldParams;
        _newParams = newParams;
        _oldMesh = oldMesh;
        _newMesh = newMesh;
    }

    public void Execute() => Apply(_newParams, _newMesh);

    public void Undo() => Apply(_oldParams, _oldMesh);

    private void Apply(ParametricPrimitive parameters, MeshData mesh)
    {
        _target.SetCustomProperty("Parametric", parameters);
        _target.MeshBlueprint = mesh;
        _target.Mesh = null;
    }
}
