using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services.UndoRedo.Commands;

public class AddObjectCommand : IUndoableCommand
{
    private readonly SceneService _sceneService;
    private readonly SceneObjectViewModel _viewModel;

    public string Description => $"Add {_viewModel.Name}";

    public AddObjectCommand(SceneService sceneService, SceneObjectViewModel viewModel)
    {
        _sceneService = sceneService;
        _viewModel = viewModel;
    }

    public void Execute()
    {
        _sceneService.AddExisting(_viewModel);
    }

    public void Undo()
    {
        _sceneService.RemoveObject(_viewModel);
    }
}
