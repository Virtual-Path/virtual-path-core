using System;
using System.IO;
using System.Linq;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// Scenario v1 import / export through the plant editor workspace and <c>.vpproj</c> document round-trips
/// with and without the optional <see cref="PlantLayout"/> section.
/// </summary>
public class PlantScenarioAndDocumentTests
{
    private static ScenarioV1 LoadFixture(string fileName)
        => ScenarioV1Json.Load(Path.Combine(AppContext.BaseDirectory, "contracts", fileName));

    private static PlantEditorViewModel NewEditor(out UndoRedoManager undo)
    {
        undo = new UndoRedoManager { RecordingEnabled = true };
        return new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo);
    }

    [Fact]
    public void ImportScenario_BuildsPlant_KeepsTemplate_AndUndoRedoRestoresBoth()
    {
        var editor = NewEditor(out var undo);
        var scenario = LoadFixture("scenario-machining.json");

        var result = editor.ImportScenario(scenario);

        Assert.True(result.IsValid, string.Join("; ", result.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.NotNull(editor.Plant);
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, editor.Plant!.EnumerateStations().Select(s => s.Id).ToArray());
        Assert.Equal("eq.cnc.vmc850@1.2.0", editor.Plant.FindStation("st_20")!.ModelId);
        Assert.Equal(PlantTreeNodeKind.Plant, editor.SelectedNode!.Kind);
        Assert.Null(editor.SelectedStation);
        Assert.NotNull(editor.ScenarioTemplate);
        Assert.True(editor.HasStatusText);
        Assert.StartsWith("Imported scenario", editor.StatusText, StringComparison.Ordinal);
        Assert.True(undo.CanUndo);
        // Loaded hierarchy is valid and has the same ids the scenario had.
        Assert.Empty(editor.Plant.Validate());

        // The imported scenario is the export template: products / orders / aisles / connections survive.
        var exported = editor.BuildScenarioForExport();
        Assert.NotNull(exported);
        Assert.Equal(editor.Plant.Id, exported!.ScenarioId);
        Assert.Equal(editor.Plant.Name, exported.Name);
        Assert.Equal(scenario.Products.Count, exported.Products.Count);
        Assert.Equal(scenario.Orders.Count, exported.Orders.Count);
        Assert.Equal(scenario.Aisles!.Count, exported.Aisles!.Count);
        Assert.Equal(scenario.Connections!.Count, exported.Connections!.Count);
        Assert.Equal(scenario.Simulation.Seeds, exported.Simulation.Seeds);
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" },
            exported.Zones.Single().Lines.Single().Stations.Select(s => s.Id).ToArray());

        // Edit a station through the inspector, then export again: the edit is reflected.
        editor.SelectedNode = editor.FindNode("st_20");
        editor.StationInspector!.Name = "VMC 850 #1";
        editor.StationInspector.PosX = 2500f;
        editor.StationInspector.RotY = 90f;
        editor.StationInspector.Width = 2600f;

        var edited = editor.BuildScenarioForExport()!;
        var st20 = edited.Zones.Single().Lines.Single().Stations.Single(s => s.Id == "st_20");
        Assert.Equal("VMC 850 #1", st20.Name);
        Assert.Equal(2500f, st20.Transform.Pos.X);
        Assert.Equal(90f, st20.Transform.RotY);
        Assert.Equal(2600f, st20.Footprint.Size.X);

        // Strict JSON round-trip → Scenario → plant mapping keeps the edit and reports no issues.
        string json = ScenarioV1Json.Serialize(edited);
        var reparsed = ScenarioV1Json.Parse(json);
        var remapped = ScenarioV1Mapper.ToPlantLayout(reparsed, editor.Library);
        Assert.True(remapped.IsValid, string.Join("; ", remapped.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.Equal("VMC 850 #1", remapped.Plant.FindStation("st_20")!.Name);
        Assert.Equal(2500f, remapped.Plant.FindStation("st_20")!.Transform.Pos.X);

        // Undoing the last inspector edit keeps the imported scenario as the export template.
        undo.Undo(); // Width
        Assert.NotNull(editor.Plant);
        Assert.Equal(2400f, editor.SelectedStation!.Footprint.Width);
        Assert.NotNull(editor.ScenarioTemplate);
        Assert.Equal(2, editor.ScenarioTemplate!.Products.Count);

        // Undo everything else: remaining inspector edits first, then the import itself.
        for (int i = 0; i < 20 && editor.Plant != null; i++)
            undo.Undo();
        Assert.Null(editor.Plant);
        Assert.Null(editor.ScenarioTemplate);
        Assert.Null(editor.SelectedNode);
        Assert.True(editor.HasNoPlant);

        // Redo the import: plant and export template both come back.
        for (int i = 0; i < 20 && editor.Plant == null; i++)
            undo.Redo();
        Assert.NotNull(editor.Plant);
        Assert.Equal(4, editor.Plant!.EnumerateStations().Count());
        Assert.NotNull(editor.ScenarioTemplate);
        Assert.Equal(2, editor.ScenarioTemplate!.Products.Count);
        Assert.Equal(3, editor.ScenarioTemplate.Orders.Count);
    }

    [Fact]
    public void ExportScenarioToFile_RoundTripsThroughJson_AndSynthesizesMinimalScenarioWithoutTemplate()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-plant-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var editor = NewEditor(out _);
            Assert.Null(editor.BuildScenarioForExport());
            Assert.False(editor.ExportScenarioToFile(Path.Combine(dir, "none.json")));
            Assert.False(File.Exists(Path.Combine(dir, "none.json")));

            // Imported scenario → file export keeps products/orders and station ids.
            var scenario = LoadFixture("scenario-palletizing.json");
            editor.ImportScenario(scenario);
            string exportedPath = Path.Combine(dir, "exported.json");
            Assert.True(editor.ExportScenarioToFile(exportedPath));
            var exported = ScenarioV1Json.Load(exportedPath);
            Assert.Equal(scenario.ScenarioId, exported.ScenarioId);
            Assert.Equal(scenario.Products.Count, exported.Products.Count);
            Assert.Equal(scenario.Orders.Count, exported.Orders.Count);
            Assert.Equal(
                scenario.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations).Select(s => s.Id),
                exported.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations).Select(s => s.Id));
            Assert.Equal(
                scenario.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations).Select(s => s.ModelId),
                exported.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations).Select(s => s.ModelId));

            // Fresh project: zone → line → two stations, no template → minimal valid scenario routing both.
            var fresh = NewEditor(out _);
            fresh.AddZone();
            fresh.AddLine();
            fresh.AddStation("eq.cnc.vmc850@1.2.0");
            fresh.AddStation("eq.cnc.lathe@2.1.0");
            var minimal = fresh.BuildScenarioForExport();
            Assert.NotNull(minimal);
            var product = Assert.Single(minimal!.Products);
            Assert.Equal("p_1", product.Id);
            Assert.Equal(new[] { "st_10", "st_20" }, product.Route.ToArray());
            Assert.Equal(8 * 3600, Assert.Single(minimal.Shifts).End);
            Assert.Empty(minimal.Orders);

            string minimalPath = Path.Combine(dir, "minimal.json");
            Assert.True(fresh.ExportScenarioToFile(minimalPath));
            var parsed = ScenarioV1Json.Load(minimalPath);
            Assert.Equal(2, parsed.Zones.Single().Lines.Single().Stations.Count);
            Assert.Equal(2, parsed.Products.Single().Route.Count);
            var remapped = ScenarioV1Mapper.ToPlantLayout(parsed, fresh.Library);
            Assert.True(remapped.IsValid, string.Join("; ", remapped.Issues.Select(i => $"{i.Code}: {i.Message}")));
            Assert.Equal(new[] { "st_10", "st_20" }, remapped.Plant.EnumerateStations().Select(s => s.Id).ToArray());
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ImportScenario_ReportsSemanticIssues_ButStillBuildsPlant()
    {
        var scenario = ScenarioV1Json.Parse("""
        {
          "schemaVersion": "1.0",
          "scenarioId": "scn_bad",
          "name": "Bad scenario",
          "units": { "length": "mm", "time": "s", "upAxis": "Y" },
          "zones": [{ "id": "zone_1", "lines": [{ "id": "line_1", "stations": [
            { "id": "st_10", "modelId": "eq.unknown.model@1.0.0", "transform": { "pos": [100, 0, 200] },
              "footprint": { "size": [1000, 800], "clearance": 200 },
              "process": { "cycleTime": { "dist": "constant", "value": 60 } } }
          ] }] }],
          "products": [{ "id": "p_1", "route": ["st_10", "st_99"] }],
          "orders": [{ "id": "wo_1", "productId": "p_missing", "qty": 10 }],
          "shifts": [{ "start": 0, "end": 28800 }],
          "simulation": { "horizon": 28800, "seeds": [1] }
        }
        """);

        var editor = NewEditor(out _);
        var result = editor.ImportScenario(scenario);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, i => i.Code == "unknown_model");
        Assert.Contains(result.Issues, i => i.Code == "route_unknown_station");
        Assert.Contains(result.Issues, i => i.Code == "order_unknown_product");
        Assert.NotNull(editor.Plant);
        Assert.Equal("eq.unknown.model@1.0.0", editor.Plant!.FindStation("st_10")!.ModelId);
        Assert.Equal(100f, editor.Plant.FindStation("st_10")!.Transform.Pos.X);
        Assert.Contains("issue", editor.StatusText);

        // Exporting still works: the plant snapshot is structurally valid and the template is preserved.
        var exported = editor.BuildScenarioForExport();
        Assert.NotNull(exported);
        Assert.Equal("eq.unknown.model@1.0.0", exported!.Zones.Single().Lines.Single().Stations.Single().ModelId);
        Assert.Equal("p_1", exported.Products.Single().Id);
        var reparsed = ScenarioV1Json.Parse(ScenarioV1Json.Serialize(exported));
        Assert.Equal("eq.unknown.model@1.0.0", reparsed.Zones.Single().Lines.Single().Stations.Single().ModelId);
    }

    [Fact]
    public void ImportScenarioFile_LoadsFixtures_InvalidJsonThrows()
    {
        var editor = NewEditor(out _);
        var result = editor.ImportScenarioFile(Path.Combine(AppContext.BaseDirectory, "contracts", "scenario-inspection-line.json"));
        Assert.True(result.IsValid);
        Assert.Equal(4, editor.Plant!.EnumerateStations().Count());

        string badPath = Path.Combine(Path.GetTempPath(), "vp-bad-scenario-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            File.WriteAllText(badPath, "{ \"schemaVersion\": \"1.0\", \"unknownField\": 1 }");
            Assert.Throws<InvalidDataException>(() => editor.ImportScenarioFile(badPath));
            // The failed import leaves the current plant untouched.
            Assert.Equal(4, editor.Plant!.EnumerateStations().Count());
        }
        finally
        {
            try { File.Delete(badPath); } catch { }
        }
    }

    [Fact]
    public void ProjectRoundTrip_PreservesPlantSection_AndLeavesExistingLoadPathUnaffected()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-plant-project-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var editor = NewEditor(out _);
            editor.AddZone();
            editor.AddLine();
            editor.AddStation("eq.cnc.vmc850@1.2.0");
            editor.SelectedNode = editor.FindNode("st_10");
            editor.StationInspector!.Name = "VMC #1";
            editor.StationInspector.PosX = 1200f;
            editor.StationInspector.RotY = 90f;
            editor.AddEquipment("eq.sensor.post@1.0.0");
            editor.SelectedNode = editor.FindNode("st_10");
            editor.AddStation("eq.conveyor.belt@1.0.0");
            var plant = editor.Plant!;

            // Scene: one user cube plus the generated plant placeholder root.
            var scene = new SceneService();
            scene.AddCube("UserCube");
            var visualRoot = PlantSceneBuilder.BuildSceneObject(plant, editor.Library);
            Assert.NotNull(visualRoot);
            scene.AddExisting(visualRoot!);
            Assert.Equal(2, scene.SceneObjects.Count);

            // Saving filters the generated plant visualization out of the scene objects.
            var saveRoots = scene.SceneObjects.Where(vm => !PlantSceneBuilder.IsPlantVisualObject(vm)).ToList();
            Assert.Equal("UserCube", Assert.Single(saveRoots).Name);

            string path = Path.Combine(dir, "with-plant.vpproj");
            ProjectService.Save(path, saveRoots, plantLayout: plant);
            string json = File.ReadAllText(path);
            Assert.Contains("\"PlantLayout\"", json);
            Assert.DoesNotContain(PlantSceneBuilder.PlantVisualMarker, json);

            // Existing load path returns only the user objects; the plant is loaded separately.
            var loadedRoots = ProjectService.Load(path);
            Assert.Equal("UserCube", Assert.Single(loadedRoots).Name);
            var loadedPlant = ProjectService.LoadPlantLayout(path);
            Assert.NotNull(loadedPlant);
            Assert.Empty(loadedPlant!.Validate());
            Assert.Equal(PlantLayoutJson.Serialize(plant), PlantLayoutJson.Serialize(loadedPlant));

            // Reopening the plant in a fresh editor rebuilds the same tree and clears the export template.
            var reopened = NewEditor(out _);
            reopened.ImportScenario(LoadFixture("scenario-machining.json"));
            Assert.NotNull(reopened.ScenarioTemplate);
            reopened.LoadPlant(loadedPlant);
            Assert.Null(reopened.ScenarioTemplate);
            Assert.Equal(2, reopened.Plant!.EnumerateStations().Count());
            Assert.Equal("VMC #1", reopened.FindNode("st_10")!.Name);
            Assert.Equal("eqp_1", Assert.Single(reopened.FindNode("st_10")!.Station!.Equipment).Id);
            Assert.Equal("eq.sensor.post@1.0.0", reopened.FindNode("eqp_1")!.Equipment!.ModelId);
            Assert.Equal(1200f, reopened.FindNode("st_10")!.Station!.Transform.Pos.X);
            Assert.Equal(PlantTreeNodeKind.Plant, reopened.SelectedNode!.Kind);

            // Projects saved without a plant section keep the previous shape and load as "no plant".
            string plainPath = Path.Combine(dir, "plain.vpproj");
            ProjectService.Save(plainPath, saveRoots);
            Assert.DoesNotContain("PlantLayout", File.ReadAllText(plainPath));
            Assert.Null(ProjectService.LoadPlantLayout(plainPath));
            Assert.Equal("UserCube", Assert.Single(ProjectService.Load(plainPath)).Name);

            var plainEditor = new PlantEditorViewModel(EquipmentLibrary.LoadDefault(),
                new UndoRedoManager { RecordingEnabled = true }, PlantLayout.Create("Temporary", "plant_tmp"));
            Assert.True(plainEditor.HasPlant);
            plainEditor.LoadPlant(ProjectService.LoadPlantLayout(plainPath));
            Assert.True(plainEditor.HasNoPlant);
            Assert.Empty(plainEditor.TreeRoots);
            Assert.Null(plainEditor.SelectedNode);
            Assert.Null(plainEditor.Plant);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
