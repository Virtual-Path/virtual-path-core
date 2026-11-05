using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

public class DeleteObjectCommand : IUndoableCommand
{
    private readonly SceneService _sceneService;
    private readonly SceneObjectViewModel _viewModel;
    private readonly SceneObjectViewModel? _parent;

    public string Description => $"Delete {_viewModel.Name}";

    public DeleteObjectCommand(SceneService sceneService, SceneObjectViewModel viewModel)
    {
        _sceneService = sceneService;
        _viewModel = viewModel;
        _parent = viewModel.Parent;
    }

    public void Execute()
    {
        _sceneService.RemoveObject(_viewModel);
    }

    public void Undo()
    {
        if (_parent != null)
            _sceneService.ReparentObject(_viewModel, _parent);
        else
            _sceneService.AddExisting(_viewModel);
    }
}
