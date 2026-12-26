using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class ScenarioSceneGeneratorTests
{
    private static readonly string[] ExampleFiles =
    {
        "scenario-inspection-line.json",
        "scenario-palletizing.json",
        "scenario-machining.json"
    };

    private static ScenarioV1 LoadExample(string fileName)
        => ScenarioV1Json.Load(PlaybackTestData.FixturePath(fileName));

    private static void AssertVector(Vector3D<float> expected, Vector3D<float> actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    [Theory]
    [InlineData("scenario-inspection-line.json")]
    [InlineData("scenario-palletizing.json")]
    [InlineData("scenario-machining.json")]
    public void Sync_ContractExamples_GeneratesOneTaggedRootPerStationMatchingPlantSceneBuilderSpecs(string fileName)
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample(fileName);
        var scene = new SceneService();

        var result = ScenarioSceneGenerator.Sync(scene, scenario, library);

        Assert.NotNull(result.Plant);
        Assert.NotNull(result.Import);
        Assert.True(result.IsValid);
        var specs = PlantSceneBuilder.BuildSpecs(result.Plant, library);
        var stationIds = specs.Where(s => s.Kind == PlantSceneSpecKind.StationBody).Select(s => s.StationId).ToList();
        Assert.NotEmpty(stationIds);
        Assert.Equal(stationIds, result.StationIds.ToArray());
        Assert.Equal(stationIds.Count, result.Added);
        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Unchanged);
        Assert.Equal(0, result.Removed);

        var generatedRoots = scene.SceneObjects.Where(ScenarioSceneGenerator.IsGeneratedObject).ToList();
        Assert.Equal(stationIds.Count, generatedRoots.Count);

        foreach (string stationId in stationIds)
        {
            var root = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.IsGeneratedObject(vm)
                && vm.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker) == stationId);
            var stationSpecs = specs.Where(s => s.StationId == stationId).ToList();
            Assert.True(ScenarioSceneGenerator.IsGeneratedObjectOrDescendant(root));
            Assert.Equal(stationSpecs.Single(s => s.Kind == PlantSceneSpecKind.StationBody).Name, root.Name);
            Assert.Null(root.SceneObject.MeshBlueprint); // assembly root
            Assert.Equal(stationId, ScenarioSceneGenerator.GetStationId(root));
            Assert.Equal(stationSpecs.Count, root.Children.Count);

            for (int i = 0; i < stationSpecs.Count; i++)
            {
                var spec = stationSpecs[i];
                var child = root.Children[i];
                string expectedKind = spec.Kind == PlantSceneSpecKind.ClearancePad
                    ? ScenarioSceneGenerator.ClearancePadKind
                    : ScenarioSceneGenerator.StationBodyKind;
                Assert.Equal(expectedKind, ScenarioSceneGenerator.GetSpecKind(child));
                Assert.Equal(stationId, ScenarioSceneGenerator.GetStationId(child));
                Assert.True(ScenarioSceneGenerator.IsGeneratedObject(child));
                Assert.Equal(spec.Name, child.Name);

                // Box dimensions come from the same footprint / clearance / model-height specs as PlantSceneBuilder.
                var primitive = child.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric");
                Assert.NotNull(primitive);
                Assert.Equal(ParametricKind.Box, primitive!.Kind);
                Assert.Equal(spec.Size.X, primitive.SizeX, 3);
                Assert.Equal(spec.Size.Y, primitive.SizeY, 3);
                Assert.Equal(spec.Size.Z, primitive.SizeZ, 3);
                Assert.NotNull(child.SceneObject.MeshBlueprint);

                // Position in scene metres (mm / 1000), body lifted by half its height, rotation rotY about +Y.
                AssertVector(spec.Position, child.SceneObject.Transform.Position);
                var rotatedX = Vector3D.Transform(Vector3D<float>.UnitX, child.SceneObject.Transform.Rotation);
                float radians = spec.RotationYDegrees * MathF.PI / 180f;
                Assert.InRange(rotatedX.X, MathF.Cos(radians) - 0.001f, MathF.Cos(radians) + 0.001f);
                Assert.InRange(rotatedX.Z, -MathF.Sin(radians) - 0.001f, -MathF.Sin(radians) + 0.001f);

                // Material colour mirrors PlantSceneBuilder: placeholder amber, resolved steel blue, unknown red, pads dark teal.
                var material = child.SceneObject.Material;
                Assert.NotNull(material);
                Assert.Equal(spec.Color, material!.Albedo);
                Assert.Equal(spec.IsPlaceholder ? "PlantPlaceholder" : "PlantEquipment", material.Name);
                Assert.Equal(spec.Kind == PlantSceneSpecKind.ClearancePad ? 0f : 0.2f, material.Metallic, 3);
                Assert.Equal(0.65f, material.Roughness, 3);

                // Station-id marker survives cloning (scene undo snapshots / duplication).
                var clone = child.Clone();
                Assert.Equal(stationId, ScenarioSceneGenerator.GetStationId(clone));
                Assert.Equal(expectedKind, ScenarioSceneGenerator.GetSpecKind(clone));
            }
        }
    }

    [Fact]
    public void Sync_ContractMachiningExample_UsesMillimetresToMetresAndRotY()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-machining.json");
        var scene = new SceneService();

        ScenarioSceneGenerator.Sync(scene, scenario, library);

        // st_10: pos [2200, 0, 3000] mm, footprint 2600×2000, clearance 1000, model eq.cnc.lathe height? (library defines it)
        var body = ScenarioSceneGenerator.FindStationBody(scene, "st_10")!;
        Assert.NotNull(body);
        var bodyPosition = body.SceneObject.Transform.Position;
        Assert.Equal(2.2f, bodyPosition.X, 3);
        Assert.Equal(3.0f, bodyPosition.Z, 3);
        var primitive = body.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!;
        Assert.Equal(primitive.SizeY * 0.5f, bodyPosition.Y, 3); // base elevation 0 + half height
        Assert.Equal(2.6f, primitive.SizeX, 3);
        Assert.Equal(2.0f, primitive.SizeZ, 3);

        var root = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_10" && ScenarioSceneGenerator.IsGeneratedObject(vm));
        var pad = root.Children.Single(c => ScenarioSceneGenerator.GetSpecKind(c) == ScenarioSceneGenerator.ClearancePadKind);
        var padPrimitive = pad.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!;
        Assert.Equal(4.6f, padPrimitive.SizeX, 3); // 2600 + 2×1000
        Assert.Equal(4.0f, padPrimitive.SizeZ, 3); // 2000 + 2×1000
        Assert.Equal(0.02f, padPrimitive.SizeY, 3);
        AssertVector(new Vector3D<float>(2.2f, 0.01f, 3.0f), pad.SceneObject.Transform.Position);
        Assert.Equal(PlantSceneBuilder.ClearancePadColor, pad.SceneObject.Material!.Albedo);
    }

    [Fact]
    public void Sync_Twice_IsIdempotentAndUpdatesObjectsInPlace()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-machining.json");
        var scene = new SceneService();

        var first = ScenarioSceneGenerator.Sync(scene, scenario, library);
        Assert.Equal(4, first.Added);
        var rootsBefore = scene.SceneObjects.ToList();
        var bodiesBefore = first.StationIds.ToDictionary(id => id, id => ScenarioSceneGenerator.FindStationBody(scene, id)!);
        var padsBefore = first.StationIds.ToDictionary(id => id, id => scene.SceneObjects
            .Single(vm => ScenarioSceneGenerator.GetStationId(vm) == id && ScenarioSceneGenerator.IsGeneratedObject(vm))
            .Children.Single(c => ScenarioSceneGenerator.GetSpecKind(c) == ScenarioSceneGenerator.ClearancePadKind));

        // Re-running the same scenario changes nothing and creates no new objects.
        var second = ScenarioSceneGenerator.Sync(scene, scenario, library);
        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Updated);
        Assert.Equal(4, second.Unchanged);
        Assert.Equal(0, second.Removed);
        Assert.Equal(rootsBefore.Count, scene.SceneObjects.Count);
        for (int i = 0; i < rootsBefore.Count; i++)
            Assert.Same(rootsBefore[i], scene.SceneObjects[i]);

        // Modify the scenario: move st_20, rename st_10 and grow its clearance, remove st_30's clearance, change st_40 model colour.
        var modified = scenario.Clone();
        var stations = modified.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations).ToList();
        var st10 = stations.Single(s => s.Id == "st_10");
        st10.Name = "Renamed lathe";
        st10.Footprint.Clearance = 2000f;
        var st20 = stations.Single(s => s.Id == "st_20");
        st20.Transform.Pos = new Vector3D<float>(7000, 0, 3500);
        st20.Transform.RotY = 90f;
        st20.Footprint.Size = new Vector2D<float>(3000, 1800);
        var st30 = stations.Single(s => s.Id == "st_30");
        st30.Footprint.Clearance = null;
        var st40 = stations.Single(s => s.Id == "st_40");
        st40.ModelId = "eq.cnc.vmc850@1.2.0"; // another resolved machining model with a different height

        var third = ScenarioSceneGenerator.Sync(scene, modified, library);
        Assert.Equal(0, third.Added);
        Assert.Equal(4, third.Updated);
        Assert.Equal(0, third.Unchanged);
        Assert.Equal(0, third.Removed);
        Assert.Equal(rootsBefore.Count, scene.SceneObjects.Count);

        // Same bag of generated roots (same object identities), no duplicates.
        var rootsAfter = scene.SceneObjects.ToList();
        Assert.Equal(rootsBefore.Count, rootsAfter.Count);
        foreach (var before in rootsBefore)
            Assert.Contains(before, rootsAfter);

        // st_10: in-place update of body & clearance pad, root renamed, marker intact.
        var root10 = rootsAfter.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_10" && ScenarioSceneGenerator.IsGeneratedObject(vm));
        Assert.Equal("Renamed lathe [st_10]", root10.Name);
        Assert.Same(bodiesBefore["st_10"], ScenarioSceneGenerator.FindStationBody(scene, "st_10"));
        var pad10 = root10.Children.Single(c => ScenarioSceneGenerator.GetSpecKind(c) == ScenarioSceneGenerator.ClearancePadKind);
        Assert.Same(padsBefore["st_10"], pad10);
        Assert.Equal(2.6f + 2f * 2.0f, pad10.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeX, 3);
        Assert.Equal("st_10", ScenarioSceneGenerator.GetStationId(pad10));
        Assert.True(ScenarioSceneGenerator.IsGeneratedObject(root10));

        // st_20: same root & body references, new position/rotation/size.
        var body20 = ScenarioSceneGenerator.FindStationBody(scene, "st_20")!;
        Assert.Same(bodiesBefore["st_20"], body20);
        AssertVector(new Vector3D<float>(7f, body20.SceneObject.Transform.Position.Y, 3.5f), body20.SceneObject.Transform.Position);
        var primitive20 = body20.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!;
        Assert.Equal(3.0f, primitive20.SizeX, 3);
        Assert.Equal(1.8f, primitive20.SizeZ, 3);
        var rotatedX = Vector3D.Transform(Vector3D<float>.UnitX, body20.SceneObject.Transform.Rotation);
        Assert.InRange(rotatedX.X, -0.001f, 0.001f);
        Assert.InRange(rotatedX.Z, -1.001f, -0.999f);
        Assert.Equal("st_20", ScenarioSceneGenerator.GetStationId(body20));
        Assert.Equal(ScenarioSceneGenerator.StationBodyKind, ScenarioSceneGenerator.GetSpecKind(body20));

        // st_30: clearance removed → pad child removed, body child kept in place.
        var root30 = rootsAfter.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_30" && ScenarioSceneGenerator.IsGeneratedObject(vm));
        Assert.Single(root30.Children);
        Assert.Equal(ScenarioSceneGenerator.StationBodyKind, ScenarioSceneGenerator.GetSpecKind(root30.Children[0]));
        Assert.Same(bodiesBefore["st_30"], root30.Children[0]);

        // st_40: model switch to another resolved machining model keeps the body object but updates size/height/material and swaps the nested parts.
        var body40 = ScenarioSceneGenerator.FindStationBody(scene, "st_40")!;
        Assert.Same(bodiesBefore["st_40"], body40);
        Assert.Equal(PlantSceneBuilder.ResolvedColor, body40.SceneObject.Material!.Albedo);
        Assert.Equal(2.4f, body40.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeY, 3);
        Assert.Equal(13, PlantEquipmentVisuals.FindParts(body40).Count); // laser marker (15 parts) → VMC850 (13 parts)

        // Re-adding clearance to st_30 recreates only the missing pad child and marks st_30 updated.
        modified.Zones[0].Lines[0].Stations.Single(s => s.Id == "st_30").Footprint.Clearance = 500f;
        var fourth = ScenarioSceneGenerator.Sync(scene, modified, library);
        Assert.Equal(0, fourth.Added);
        Assert.Equal(1, fourth.Updated);
        Assert.Equal(3, fourth.Unchanged);
        Assert.Single(root30.Children, c => ScenarioSceneGenerator.GetSpecKind(c) == ScenarioSceneGenerator.ClearancePadKind);
        Assert.Equal(ScenarioSceneGenerator.ClearancePadKind, ScenarioSceneGenerator.GetSpecKind(root30.Children[1]));
    }

    [Fact]
    public void Sync_RemovesDeletedStations_AddsNewOnes_AndLeavesUserObjectsUntouched()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-inspection-line.json");
        var scene = new SceneService();

        var userCube = scene.AddCube("User cube");
        userCube.SceneObject.Transform.Position = new Vector3D<float>(1, 2, 3);
        var userMat = userCube.SceneObject.Material!;
        var userMaterialSnapshot = (userMat.Albedo, userMat.Metallic, userMat.Roughness, userMat.Name);

        var first = ScenarioSceneGenerator.Sync(scene, scenario, library);
        Assert.Equal(4, first.Added);
        Assert.Contains(userCube, scene.SceneObjects);
        Assert.False(ScenarioSceneGenerator.IsGeneratedObject(userCube));
        Assert.Null(ScenarioSceneGenerator.GetStationId(userCube));
        Assert.Equal(5, scene.SceneObjects.Count);

        var root40 = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_40" && ScenarioSceneGenerator.IsGeneratedObject(vm));
        var root10 = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_10" && ScenarioSceneGenerator.IsGeneratedObject(vm));

        // Remove st_40, add st_50, move st_10.
        var modified = scenario.Clone();
        var line = modified.Zones[0].Lines[0];
        line.Stations.RemoveAll(s => s.Id == "st_40");
        line.Stations.Single(s => s.Id == "st_10").Transform.Pos = new Vector3D<float>(1500, 0, 4200);
        line.Stations.Add(new ScenarioStation
        {
            Id = "st_50",
            Name = "Final packer",
            ModelId = "eq.packer.carton@1.0.0",
            Transform = new ScenarioTransform { Pos = new Vector3D<float>(13000, 100, 5000), RotY = 180f },
            Footprint = new ScenarioFootprint { Size = new Vector2D<float>(2000, 1500), Clearance = 300f }
        });

        var second = ScenarioSceneGenerator.Sync(scene, modified, library);

        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_50" }, second.StationIds.ToArray());
        Assert.Equal(1, second.Added);
        Assert.Equal(1, second.Removed);
        Assert.Equal(1, second.Updated);
        Assert.Equal(2, second.Unchanged);

        Assert.DoesNotContain(root40, scene.SceneObjects);
        Assert.Same(root10, scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_10" && ScenarioSceneGenerator.IsGeneratedObject(vm)));
        var body10 = ScenarioSceneGenerator.FindStationBody(scene, "st_10")!;
        AssertVector(new Vector3D<float>(1.5f, body10.SceneObject.Transform.Position.Y, 4.2f), body10.SceneObject.Transform.Position);

        var root50 = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == "st_50" && ScenarioSceneGenerator.IsGeneratedObject(vm));
        Assert.Equal("Final packer [st_50]", root50.Name);
        Assert.Equal(2, root50.Children.Count); // clearance pad + body
        var body50 = ScenarioSceneGenerator.FindStationBody(scene, "st_50")!;
        AssertVector(new Vector3D<float>(13f, 0.1f + body50.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeY * 0.5f, 5f), body50.SceneObject.Transform.Position);
        Assert.Equal(2.0f, body50.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeX, 3);
        Assert.Equal(1.5f, body50.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeZ, 3);
        Assert.Equal("st_50", ScenarioSceneGenerator.GetStationId(body50));

        // User object untouched by every sync.
        Assert.Contains(userCube, scene.SceneObjects);
        AssertVector(new Vector3D<float>(1, 2, 3), userCube.SceneObject.Transform.Position);
        Assert.Equal(userMaterialSnapshot, (userCube.SceneObject.Material!.Albedo, userCube.SceneObject.Material.Metallic, userCube.SceneObject.Material.Roughness, userCube.SceneObject.Material.Name));

        // An empty scenario removes every generated root but keeps the user object.
        var cleared = ScenarioSceneGenerator.Sync(scene, new ScenarioV1 { ScenarioId = "scn_empty", Name = "Empty" }, library);
        Assert.Empty(cleared.StationIds);
        Assert.Equal(4, cleared.Removed);
        Assert.Equal(new[] { userCube }, scene.SceneObjects.ToArray());
        Assert.False(ScenarioSceneGenerator.HasGeneratedObjects(scene));
    }

    [Fact]
    public void Sync_UnknownModel_UsesUnknownColourAndDefaultHeight_AndReportsIssue()
    {
        var scenario = LoadExample("scenario-inspection-line.json");
        var station = scenario.Zones[0].Lines[0].Stations[0];
        station.ModelId = "eq.custom.mystery@1.0.0";
        station.Footprint.Clearance = null;
        var library = EquipmentLibrary.LoadDefault();
        var scene = new SceneService();

        var result = ScenarioSceneGenerator.Sync(scene, scenario, library);

        Assert.False(result.IsValid);
        Assert.Contains(result.Issues, i => i.Code == "unknown_model");
        Assert.NotNull(result.Plant);
        Assert.Equal("eq.custom.mystery@1.0.0", result.Plant!.FindStation(station.Id)!.ModelId);

        var body = ScenarioSceneGenerator.FindStationBody(scene, station.Id)!;
        Assert.Equal(PlantSceneBuilder.UnknownColor, body.SceneObject.Material!.Albedo);
        var primitive = body.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!;
        Assert.Equal(PlantSceneBuilder.DefaultHeightMm / 1000f, primitive.SizeY, 3);
        var root = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.GetStationId(vm) == station.Id && ScenarioSceneGenerator.IsGeneratedObject(vm));
        Assert.Single(root.Children); // no clearance → no pad
    }

    [Fact]
    public void MainViewModel_GenerateScenarioScene_UpdatesPlant_SavesOnlyUserObjects_AndKeepsMarkers()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        string dir = Path.Combine(Path.GetTempPath(), "vp-scenegen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel(new SceneService());
            var cube = vm.SceneService.AddCube("UserCube");
            var scenario = LoadExample("scenario-machining.json");

            var result = vm.GenerateScenarioScene(scenario);

            Assert.True(result.IsValid);
            Assert.NotNull(result.Plant);
            Assert.Equal(4, result.Added);
            Assert.Equal(4, result.StationCount);
            Assert.Equal(4, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.NotNull(vm.Plant.ScenarioTemplate);
            Assert.True(vm.IsModified);

            // Generated per-station roots replaced the single plant placeholder root (no duplicate visual).
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            var generated = vm.SceneObjects.Where(ScenarioSceneGenerator.IsGeneratedObject).ToList();
            Assert.Equal(4, generated.Count);
            Assert.All(generated, root =>
            {
                Assert.True(ScenarioSceneGenerator.IsGeneratedObject(root));
                Assert.NotNull(root.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker));
                Assert.All(root.Children, child =>
                {
                    Assert.True(ScenarioSceneGenerator.IsGeneratedObject(child));
                    Assert.Equal(root.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker), ScenarioSceneGenerator.GetStationId(child));
                });
            });
            Assert.Contains(cube, vm.SceneObjects);

            // Save filter: only the user cube is persisted; generated objects (and their station ids) never reach the .vpproj.
            var rootsForSave = vm.SceneRootsForSave();
            Assert.Equal(new[] { cube }, rootsForSave.ToArray());
            string path = Path.Combine(dir, "scene.vpproj");
            ProjectService.Save(path, rootsForSave, vm.SceneService.Animation, "scene", null, null, null, null, vm.Plant.Plant);
            string savedText = File.ReadAllText(path);
            Assert.Contains("UserCube", savedText);
            using (var savedDoc = System.Text.Json.JsonDocument.Parse(savedText))
            {
                // Only the user object is in the scene Objects section; the plant layout section is still saved.
                var objects = savedDoc.RootElement.GetProperty("Objects");
                Assert.Equal(1, objects.GetArrayLength());
                Assert.Equal("UserCube", objects[0].GetProperty("Name").GetString());
                string objectsJson = objects.GetRawText();
                Assert.DoesNotContain("st_10", objectsJson);
                Assert.DoesNotContain(ScenarioSceneGenerator.GeneratedMarker, objectsJson);
                Assert.DoesNotContain(ScenarioSceneGenerator.StationIdMarker, objectsJson);
                Assert.True(savedDoc.RootElement.TryGetProperty("PlantLayout", out var savedPlant));
                Assert.Contains("st_10", savedPlant.GetRawText()); // the plant explorer data reloads from PlantLayout
            }
            var loaded = ProjectService.Load(path);
            Assert.Equal("UserCube", Assert.Single(loaded).Name);
            Assert.NotNull(ProjectService.LoadPlantLayout(path));

            // Re-sync with a modified scenario: kept stations update in place, removed stations disappear,
            // no duplicate root appears and the user object stays untouched.
            var root10 = generated.Single(vm2 => ScenarioSceneGenerator.GetStationId(vm2) == "st_10" && ScenarioSceneGenerator.IsGeneratedObject(vm2));
            var root40 = generated.Single(vm2 => ScenarioSceneGenerator.GetStationId(vm2) == "st_40" && ScenarioSceneGenerator.IsGeneratedObject(vm2));
            vm.SetSelectedObject(root40);
            var modified = scenario.Clone();
            var line = modified.Zones[0].Lines[0];
            line.Stations.RemoveAll(s => s.Id == "st_40");
            line.Stations.Single(s => s.Id == "st_10").Transform.Pos = new Vector3D<float>(5000, 0, 3000);

            var resync = vm.GenerateScenarioScene(modified);

            Assert.Equal(0, resync.Added);
            Assert.Equal(1, resync.Removed);
            Assert.Equal(3, resync.StationCount);
            Assert.Equal(3, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.Equal(3, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.DoesNotContain(root40, vm.SceneObjects);
            Assert.Contains(root10, vm.SceneObjects);
            Assert.Null(vm.SelectedObject); // removed generated root dropped from selection
            var body10 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!;
            Assert.Equal(5.0f, body10.SceneObject.Transform.Position.X, 3);
            Assert.Contains(cube, vm.SceneObjects);
            Assert.Equal(new[] { cube }, vm.SceneRootsForSave().ToArray());

            // Plant explorer edits after generation keep the generated station objects in sync (no PlantVisual root added).
            vm.Plant.SelectedNode = vm.Plant.FindNode("st_10");
            vm.Plant.StationInspector!.PosX = 6500f;
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.Equal(6.5f, ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!.SceneObject.Transform.Position.X, 3);
            Assert.Equal(3, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));

            // Deleting a station in the plant explorer removes its generated root.
            vm.Plant.SelectedNode = vm.Plant.FindNode("st_20");
            Assert.True(vm.Plant.DeleteNode(vm.Plant.SelectedNode));
            Assert.Null(ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_20"));
            Assert.Equal(2, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public async System.Threading.Tasks.Task MainViewModel_LoadScenarioFromPath_ReportsIssuesThroughDialogAndStillGenerates()
    {
        // Parse failure path: GenerateScenarioSceneFromPathAsync shows an error dialog and returns null.
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        string dir = Path.Combine(Path.GetTempPath(), "vp-scenegen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel(new SceneService());
            string badPath = Path.Combine(dir, "bad.json");
            File.WriteAllText(badPath, "{ not valid scenario");
            var bad = await vm.GenerateScenarioSceneFromPathAsync(badPath);
            Assert.Null(bad);
            Assert.Empty(vm.SceneObjects);

            string goodPath = Path.Combine(dir, "scenario.json");
            var scenario = LoadExample("scenario-palletizing.json");
            ScenarioV1Json.Save(goodPath, scenario);
            var good = await vm.GenerateScenarioSceneFromPathAsync(goodPath);
            Assert.NotNull(good);
            Assert.True(good!.IsValid);
            Assert.Equal(good.StationCount, vm.Plant.Plant!.EnumerateStations().Count());
            Assert.Equal(good.StationCount, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
