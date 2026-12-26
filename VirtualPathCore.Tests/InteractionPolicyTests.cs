using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>UI-free interaction rules wired into the main window: Edit menu state, Delete routing, drops, playback guards.</summary>
public class InteractionPolicyTests
{
    [Fact]
    public void EditMenu_Enablement_TracksSelectionSidebarTabAndPlaybackMode()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            Assert.False(vm.CanUndoEditing);
            Assert.False(vm.CanRedoEditing);
            Assert.False(vm.CanDeleteSelection);
            Assert.False(vm.CanDuplicateSelection);
            Assert.False(vm.DeleteSelectionCommand.CanExecute(null));

            // Add selects the new cube and records an undo step.
            vm.AddCubeCommand.Execute(null);
            Assert.True(vm.CanUndoEditing);
            Assert.False(vm.CanRedoEditing);
            Assert.True(vm.CanDeleteSelection);
            Assert.True(vm.CanDuplicateSelection);
            Assert.True(vm.DeleteSelectionCommand.CanExecute(null));

            // Undo empties the history and clears the selection of the removed object.
            vm.UndoCommand.Execute(null);
            Assert.False(vm.CanUndoEditing);
            Assert.True(vm.CanRedoEditing);
            Assert.False(vm.CanDeleteSelection);
            Assert.False(vm.CanDuplicateSelection);
            Assert.False(vm.DeleteSelectionCommand.CanExecute(null));

            // A selection without history enables Delete/Duplicate but not Undo/Redo.
            var cube = vm.SceneService.AddCube("Cube");
            var cubeVm = vm.SceneObjects.Single(o => ReferenceEquals(o.SceneObject, cube.SceneObject));
            vm.SetSelectedObject(cubeVm);
            Assert.True(vm.CanDeleteSelection);
            Assert.True(vm.CanDuplicateSelection);
            Assert.False(vm.CanUndoEditing);
            Assert.True(vm.CanRedoEditing);

            // Playback pauses every editing entry point in the Edit menu.
            vm.ShowPlaybackDockCommand.Execute(null);
            Assert.True(vm.IsPlaybackMode);
            Assert.False(vm.CanUndoEditing);
            Assert.False(vm.CanRedoEditing);
            Assert.False(vm.CanDeleteSelection);
            Assert.False(vm.CanDuplicateSelection);
            Assert.False(vm.DeleteSelectionCommand.CanExecute(null));

            // Exiting playback restores them.
            vm.ShowTimelineDockCommand.Execute(null);
            Assert.False(vm.IsPlaybackMode);
            Assert.True(vm.CanRedoEditing);
            Assert.True(vm.CanDeleteSelection);
            Assert.True(vm.CanDuplicateSelection);
            Assert.True(vm.DeleteSelectionCommand.CanExecute(null));
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public void EditMenu_Delete_RoutesToPlantNodeOnPlantTab_ElseSceneSelection()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            vm.AddCubeCommand.Execute(null);
            var cube = vm.SceneObjects.Single();

            // Plant tab + selected plant node: Edit → Delete removes the plant node, never the scene object.
            vm.SetSidebarTab(1);
            vm.Plant.AddZoneCommand.Execute(null);
            Assert.NotNull(vm.Plant.Plant);
            var zoneId = vm.Plant.SelectedNode!.Id;
            Assert.True(vm.CanDeleteSelection);
            Assert.True(vm.DeleteSelectionCommand.CanExecute(null));

            vm.DeleteSelectionCommand.Execute(null);
            Assert.Null(vm.Plant.FindNode(zoneId));
            Assert.Empty(vm.Plant.Plant!.Zones);
            Assert.Contains(cube, vm.SceneObjects); // scene object untouched

            // Scene tab active: the plant selection is ignored and the scene selection is deleted instead.
            vm.Plant.SelectedNode = vm.Plant.TreeRoots.First();
            vm.SetSidebarTab(0);
            vm.SetSelectedObject(cube);
            Assert.True(vm.CanDeleteSelection);
            vm.DeleteSelectionCommand.Execute(null);
            Assert.Empty(vm.SceneObjects);
            Assert.NotNull(vm.Plant.Plant);

            // Nothing selected on the Scene tab: Delete is disabled even though a plant node exists.
            Assert.False(vm.CanDeleteSelection);
            Assert.False(vm.DeleteSelectionCommand.CanExecute(null));
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public async Task PlaybackMode_GuardsImportAndEditingDrops()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            vm.ShowPlaybackDockCommand.Execute(null);
            Assert.True(vm.IsPlaybackMode);

            // Model / scenario drops are ignored while playback pauses editing.
            await vm.HandleDroppedFileAsync("C:/does-not-exist/model.glb");
            Assert.Empty(vm.SceneObjects);
            await vm.HandleDroppedFileAsync(PlaybackTestData.FixturePath("scenario-machining.json"));
            Assert.False(vm.IsModified);
            Assert.Null(vm.Plant.Plant);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public async Task DroppedScenarioJson_GeneratesStations_AndUnsupportedFileIsIgnoredGracefully()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            await vm.HandleDroppedFileAsync(PlaybackTestData.FixturePath("scenario-machining.json"));
            Assert.NotNull(vm.Plant.Plant);
            Assert.Equal(4, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.Contains(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);

            // Unknown extension: surfaces a warning (headless dialog service is a no-op) and leaves the scene intact.
            int sceneCount = vm.SceneObjects.Count;
            await vm.HandleDroppedFilesAsync(new[] { Path.Combine(Path.GetTempPath(), "notes.txt") });
            Assert.Equal(sceneCount, vm.SceneObjects.Count);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public async Task DroppedProjectFile_TakesPrecedenceOverOtherDroppedFiles()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            // Missing project: the open fails and the other dropped files are not imported on top of it.
            string missingProject = Path.Combine(Path.GetTempPath(), "vp-missing-" + Guid.NewGuid().ToString("N") + ".vpproj");
            await vm.HandleDroppedFilesAsync(new[] { PlaybackTestData.FixturePath("scenario-machining.json"), missingProject });
            Assert.Null(vm.Plant.Plant);
            Assert.Empty(vm.SceneObjects);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public void PlaybackStationPick_SyncsPlantTreeSelection_BothWays()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            var scenario = ScenarioV1Json.Load(PlaybackTestData.FixturePath("scenario-machining.json"));
            vm.ImportScenario(scenario);
            var cube = vm.SceneService.AddCube("UserCube");
            var cubeVm = vm.SceneObjects.Single(o => ReferenceEquals(o.SceneObject, cube.SceneObject));

            vm.ShowPlaybackDockCommand.Execute(null);
            var body30 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_30")!;

            // Viewport pick during playback selects the station in both the KPI panel and the plant explorer.
            Assert.True(vm.SelectPlaybackStationFromObject(body30));
            Assert.Equal("st_30", vm.Playback.SelectedStationId);
            Assert.Equal("st_30", vm.Plant.SelectedNode?.Id);
            Assert.Equal("st_30", vm.Plant.SelectedStation?.Id);

            // Clicking a non-station object clears both selections.
            Assert.False(vm.SelectPlaybackStationFromObject(cubeVm));
            Assert.Null(vm.Playback.SelectedStationId);
            Assert.Null(vm.Plant.SelectedNode);
            Assert.False(vm.Playback.HasSelectedStation);

            // Selecting a station in the plant explorer still mirrors into the KPI panel.
            vm.Plant.SelectedNode = vm.Plant.FindNode("st_40");
            Assert.Equal("st_40", vm.Playback.SelectedStationId);
            Assert.Equal("st_40", vm.Playback.SelectedStationStats?.StationId);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }
}
