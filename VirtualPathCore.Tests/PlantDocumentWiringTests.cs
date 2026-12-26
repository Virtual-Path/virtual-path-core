using System;
using System.IO;
using System.Linq;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// Document-level wiring of the plant workspace into <see cref="MainViewModel"/>: shared station selection,
/// placeholder scene refresh/filtering, dirty tracking and Scenario v1 import/export status.
/// </summary>
public class PlantDocumentWiringTests
{
    [Fact]
    public void MainViewModel_PlantEdits_RefreshPlaceholderScene_SetDirty_AndKeepSelectionInSync()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            Assert.NotNull(vm.Plant);
            Assert.Null(vm.SelectedStation);
            Assert.False(vm.HasSelectedStation);
            Assert.Empty(vm.SceneRootsForSave());
            Assert.False(string.IsNullOrEmpty(vm.Title));

            bool stationNotified = false;
            vm.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(MainViewModel.SelectedStation))
                    stationNotified = true;
            };

            vm.Plant.AddZone();
            vm.Plant.AddLine();
            var station = vm.Plant.AddStation("eq.cnc.vmc850@1.2.0");
            Assert.NotNull(station);
            Assert.True(vm.IsModified);
            Assert.NotNull(vm.SelectedStation);
            Assert.True(vm.HasSelectedStation);
            Assert.True(stationNotified);

            // Placeholder visualization is added as a tagged scene root, excluded from project saves.
            var visualRoot = Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.Equal(2, visualRoot.Children.Count); // clearance pad + body
            Assert.Empty(vm.SceneRootsForSave());
            Assert.False(vm.ShowObjectInspector);
            Assert.False(vm.ShowInspectorChrome);
            Assert.False(vm.ShowEmptyState);

            // Plant edits rebuild (never duplicate) the placeholder root.
            vm.Plant.StationInspector!.PosX = 2500f;
            var rebuilt = Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.NotSame(visualRoot, rebuilt);
            Assert.Equal(2.5f, rebuilt.Children[0].SceneObject.Transform.Position.X, 3);
            Assert.Equal(2.5f, rebuilt.Children[1].SceneObject.Transform.Position.X, 3);

            // Selecting a scene object clears the station selection and brings the object inspector back.
            var cube = vm.SceneService.AddCube("UserCube");
            vm.SetSelectedObject(cube);
            Assert.Null(vm.SelectedStation);
            Assert.False(vm.HasSelectedStation);
            Assert.True(vm.ShowObjectInspector);
            Assert.True(vm.ShowInspectorChrome);
            Assert.Equal("UserCube", Assert.Single(vm.SceneRootsForSave()).Name);
            // The plant visuals stay in the scene (not part of the user's object selection).
            Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);

            // Selecting a station again hides the object inspector but keeps the scene object selected.
            vm.Plant.SelectedNode = vm.Plant.FindNode(station!.Id);
            Assert.Same(station, vm.SelectedStation);
            Assert.False(vm.ShowObjectInspector);
            Assert.False(vm.ShowInspectorChrome);
            Assert.Same(cube, vm.SelectedObject);

            // Explicit visualization refresh (e.g. after generating a scene) never duplicates roots.
            vm.RefreshPlantVisualization();
            Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.Single(vm.SceneObjects, o => o.Name == "UserCube");

            // Deleting the only station removes the placeholder root entirely.
            vm.Plant.SelectedNode = vm.Plant.FindNode(station.Id);
            Assert.True(vm.Plant.DeleteNode(vm.Plant.SelectedNode));
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.Single(vm.SceneRootsForSave());
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public void MainViewModel_ImportAndExportScenario_UsePlantWorkspace_AndReportStatus()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        string dir = Path.Combine(Path.GetTempPath(), "vp-mainvm-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel(new SceneService());
            string path = Path.Combine(dir, "scenario.json");
            Assert.False(vm.ExportScenarioToPath(path));
            Assert.False(File.Exists(path));

            // Import a contract fixture through the MainViewModel entry point.
            var scenario = ScenarioV1Json.Load(Path.Combine(AppContext.BaseDirectory, "contracts", "scenario-machining.json"));
            var result = vm.ImportScenario(scenario);
            Assert.True(result.IsValid);
            Assert.Equal(4, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.NotNull(vm.Plant.ScenarioTemplate);
            Assert.False(string.IsNullOrWhiteSpace(vm.CameraInfo));
            Assert.True(vm.IsModified);

            // The placeholder scene matches the spec list built from the imported plant.
            var visualRoot = Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            var specs = PlantSceneBuilder.BuildSpecs(vm.Plant.Plant, vm.Plant.Library);
            Assert.NotEmpty(specs);
            Assert.Equal(specs.Count, visualRoot.Children.Count);
            Assert.Empty(vm.SceneRootsForSave());

            // Export writes Scenario v1 JSON with the imported template's products/orders.
            Assert.True(vm.ExportScenarioToPath(path));
            Assert.True(File.Exists(path));
            var exported = ScenarioV1Json.Load(path);
            Assert.Equal(4, exported.Zones.Single().Lines.Single().Stations.Count);
            Assert.Equal(scenario.Products.Count, exported.Products.Count);
            Assert.Equal(scenario.Orders.Count, exported.Orders.Count);
            Assert.Contains("st_40", File.ReadAllText(path));
            Assert.Contains("eq.marker.laser@1.0.0", File.ReadAllText(path));

            // Undo the import via the global undo stack: plant, template and placeholder scene are cleared.
            UndoRedoManager.Instance.Undo();
            Assert.Null(vm.Plant.Plant);
            Assert.Null(vm.Plant.ScenarioTemplate);
            Assert.Null(vm.SelectedStation);
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            UndoRedoManager.Instance.Redo();
            Assert.Equal(4, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
