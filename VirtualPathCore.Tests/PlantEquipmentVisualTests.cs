using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// Scene-graph integration of the resolved equipment meshes: nested model containers under station bodies,
/// shared geometry, static batching friendliness, playback recolouring, spatial index wiring and localization.
/// </summary>
public class PlantEquipmentVisualTests
{
    private static ScenarioV1 LoadExample(string fileName) => ScenarioV1Json.Load(PlaybackTestData.FixturePath(fileName));

    private static void CollectSceneObjects(IEnumerable<SceneObjectViewModel> roots, List<SceneObjectViewModel> output)
    {
        foreach (var vm in roots)
        {
            output.Add(vm);
            if (vm.Children.Count > 0) CollectSceneObjects(vm.Children, output);
        }
    }

    private static PlantLayout BuildPlantWithStations(string modelId, int count, float spacingMm = 6000f)
    {
        var plant = PlantLayout.Create("N belts", "plant_belts");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        for (int i = 0; i < count; i++)
        {
            var station = plant.AddStation(line.Id, modelId, $"Conveyor {i}", $"st_{i + 1:00}");
            station.Transform = StationTransform.At(i * spacingMm, 0f, 0f);
            station.Footprint = StationFootprint.Create(3000f, 900f, 600f);
        }
        return plant;
    }

    private static SceneObjectViewModel Body(SceneObjectViewModel root, string stationName)
        => root.Children.Single(c => c.Name.StartsWith(stationName + " [", StringComparison.Ordinal));

    // ---------- PlantSceneBuilder ----------

    [Fact]
    public void BuildSceneObject_AttachesResolvedMesh_PlaceholderShell_AndKeepsUnknownPlain()
    {
        var plant = PlantLayout.Create("Visuals", "plant_vis");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        var belt = plant.AddStation(line.Id, "eq.conveyor.belt@1.0.0", "Belt", "st_belt");
        belt.Transform = StationTransform.At(0f, 0f, 0f);
        var roller = plant.AddStation(line.Id, "eq.conveyor.roller@1.0.0", "Roller", "st_roller");
        roller.Transform = StationTransform.At(5000f, 0f, 0f);
        var cnc = plant.AddStation(line.Id, "eq.cnc.lathe@2.1.0", "Lathe", "st_cnc");
        cnc.Transform = StationTransform.At(10000f, 0f, 0f);
        var legacy = plant.AddStation(line.Id, "eq.legacy.lathe@1.0.0", "Legacy", "st_legacy");
        legacy.Transform = StationTransform.At(15000f, 0f, 0f);
        var mystery = plant.AddStation(line.Id, "eq.custom.mystery@1.0.0", "Mystery", "st_x");
        mystery.Transform = StationTransform.At(20000f, 0f, 0f);
        var library = EquipmentLibrary.LoadDefault();
        // Legacy manifest entry: builtin:placeholder/... stays an explicit fallback for old manifests.
        library.Models.Add(EquipmentModelDefinition.Create("eq.legacy.lathe", "1.0.0", "Legacy Lathe", "machining",
            "builtin:placeholder/cnc-lathe", 2600, 2000, 1800));
        var resolver = new PlantModelMeshResolver();
        var options = new PlantVisualOptions { Resolver = resolver, DetailOverride = EquipmentDetailLevel.Detailed };

        var root = PlantSceneBuilder.BuildSceneObject(plant, library, options: options)!;
        Assert.True(PlantSceneBuilder.IsPlantVisualObject(root));
        // Root children are still exactly the PlantSceneBuilder specs (pads + station bodies) in declaration order.
        var specs = PlantSceneBuilder.BuildSpecs(plant, library);
        Assert.Equal(specs.Count, root.Children.Count);
        Assert.Equal(specs.Select(s => s.Name).ToArray(), root.Children.Select(c => c.Name).ToArray());

        // --- Belt conveyor: real inspection-line conveyor composite replaces the legacy box.
        var beltBody = Body(root, "Belt");
        Assert.Equal(specs.Single(s => s.StationId == "st_belt" && s.Kind == PlantSceneSpecKind.StationBody).Position, beltBody.SceneObject.Transform.Position);
        Assert.False(beltBody.SceneObject.Active); // real mesh replaces the legacy box
        Assert.NotNull(beltBody.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")); // logical node keeps its spec
        var beltContainer = PlantEquipmentVisuals.FindContainer(beltBody)!;
        Assert.NotNull(beltContainer);
        Assert.Equal(6, beltContainer.Children.Count);
        Assert.Equal(new[] { "Conveyor_Frame", "Conveyor_Skirt", "Conveyor_Belt", "Conveyor_Rollers", "Conveyor_Drive", "Conveyor_Guides" },
            beltContainer.Children.Select(c => c.SceneObject.GetCustomProperty<string>(PlantEquipmentVisuals.PartNameProperty)).ToArray());
        Assert.All(beltContainer.Children, part =>
        {
            Assert.True(PlantEquipmentVisuals.IsModelPart(part));
            Assert.True(part.SceneObject.Active);
            Assert.NotNull(part.SceneObject.MeshBlueprint);
            Assert.NotNull(part.SceneObject.Material);
            Assert.True(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(part));
        });
        // The container is anchored at the station base and maps the model envelope onto the station footprint.
        var beltSpec = specs.Single(s => s.StationId == "st_belt" && s.Kind == PlantSceneSpecKind.StationBody);
        var beltDescriptor = resolver.Resolve(library.Find("eq.conveyor.belt@1.0.0")!);
        Assert.Equal(new Vector3D<float>(0f, -beltSpec.Size.Y * 0.5f, 0f), beltContainer.SceneObject.Transform.Position);
        AssertVector(PlantEquipmentVisuals.ScaleFor(beltSpec, beltDescriptor), beltContainer.SceneObject.Transform.Scale);
        // Shared geometry: container parts reference the descriptor's MeshData instances directly.
        for (int i = 0; i < beltDescriptor.Parts.Count; i++)
            Assert.Same(beltDescriptor.Parts[i].Mesh, beltContainer.Children[i].SceneObject.MeshBlueprint);

        // --- Roller conveyor: multi-roller bed composite (2 merged parts, 3.0 × 0.8 × 1.0 m model).
        var rollerBody = Body(root, "Roller");
        Assert.False(rollerBody.SceneObject.Active);
        var rollerParts = PlantEquipmentVisuals.FindParts(rollerBody);
        Assert.Equal(new[] { "Rollers", "RollerShafts" }, rollerParts.Select(p => p.Name).ToArray());
        Assert.Equal(2, rollerParts.Count);

        // --- CNC lathe: dedicated procedural mesh (enclosure, window, spindle/chuck, control panel, chip tray), envelope box hidden.
        var cncBody = Body(root, "Lathe");
        Assert.False(cncBody.SceneObject.Active);
        Assert.Equal(PlantSceneBuilder.ResolvedColor, cncBody.SceneObject.Material!.Albedo); // legacy material untouched
        var cncParts = PlantEquipmentVisuals.FindParts(cncBody);
        Assert.Equal(11, cncParts.Count);
        Assert.Equal(new[] { "Base", "Enclosure", "DoorFrame", "ChipTray", "Spindle", "ChuckJaws", "Window", "ControlArm", "ControlPanel", "Screen", "PanelButtons" },
            cncParts.Select(p => p.Name).ToArray());
        Assert.Contains(cncParts, p => p.SceneObject.Material!.Detail == SurfaceDetail.WindowGlass);
        Assert.Contains(cncParts, p => p.SceneObject.Material!.Detail == SurfaceDetail.Screen && p.SceneObject.Material.EmissiveIntensity > 0f);
        Assert.DoesNotContain(cncParts, p => p.Name is "Plinth" or "CategoryBand" or "Cap");
        var cncDescriptor = resolver.Resolve(library.Find("eq.cnc.lathe@2.1.0")!);
        for (int i = 0; i < cncDescriptor.Parts.Count; i++)
            Assert.Same(cncDescriptor.Parts[i].Mesh, cncParts[i].SceneObject.MeshBlueprint);

        // --- Legacy placeholder model: legacy box hidden, improved shell with 4 parts (plinth / amber cabinet / category band / cap).
        var legacyBody = Body(root, "Legacy");
        Assert.False(legacyBody.SceneObject.Active);
        Assert.Equal(PlantSceneBuilder.PlaceholderColor, legacyBody.SceneObject.Material!.Albedo); // legacy material untouched
        var legacyParts = PlantEquipmentVisuals.FindParts(legacyBody);
        Assert.Equal(new[] { "Plinth", "Cabinet", "CategoryBand", "Cap" }, legacyParts.Select(p => p.Name).ToArray());
        Assert.Equal(PlantSceneBuilder.PlaceholderColor, legacyParts[1].SceneObject.Material!.Albedo);
        Assert.Equal(EquipmentPalette.PlaceholderTint("machining"), legacyParts[2].SceneObject.Material!.Albedo);
        Assert.Equal(SurfaceDetail.PaintedMetal, legacyParts[1].SceneObject.Material!.Detail);
        Assert.NotEqual(legacyParts[0].SceneObject.Material!.Albedo, legacyParts[2].SceneObject.Material!.Albedo);
        Assert.NotEqual(EquipmentPalette.PlaceholderTint("machining"), EquipmentPalette.PlaceholderTint("packaging"));

        // --- Unknown model: no nested container, plain red legacy box stays visible.
        var mysteryBody = Body(root, "Mystery");
        Assert.Null(PlantEquipmentVisuals.FindContainer(mysteryBody));
        Assert.True(mysteryBody.SceneObject.Active);
        Assert.Equal(PlantSceneBuilder.UnknownColor, mysteryBody.SceneObject.Material!.Albedo);
        Assert.Empty(PlantEquipmentVisuals.FindParts(mysteryBody));

        // Descriptor cache: one build per distinct model (belt, roller, lathe, legacy placeholder, unknown).
        Assert.Equal(5, resolver.BuildCount);
    }

    [Fact]
    public void BuildSceneObject_AutoLod_SwitchesLargePlantToSimplifiedSilhouettes()
    {
        var plant = BuildPlantWithStations("eq.conveyor.belt@1.0.0", 90);
        var library = EquipmentLibrary.LoadDefault();
        var resolver = new PlantModelMeshResolver();
        var options = new PlantVisualOptions { Resolver = resolver };
        var root = PlantSceneBuilder.BuildSceneObject(plant, library, options: options)!;

        var bodies = root.Children.Where(c => !c.Name.StartsWith("Clearance", StringComparison.Ordinal)).ToList();
        Assert.Equal(90, bodies.Count);
        // 90 > DetailedStationLimit (80) → every station uses the single-part silhouette descriptor (built once).
        Assert.Equal(1, resolver.BuildCount);
        Assert.All(bodies, body =>
        {
            Assert.False(body.SceneObject.Active);
            var parts = PlantEquipmentVisuals.FindParts(body);
            Assert.Single(parts);
            Assert.Equal("Silhouette", parts[0].Name);
            Assert.Equal(EquipmentPalette.CategoryColor("conveyor"), parts[0].SceneObject.Material!.Albedo);
        });
        var containers = bodies.Select(PlantEquipmentVisuals.FindContainer).Where(c => c != null).ToList();
        Assert.Equal(90, containers.Count);
        Assert.All(containers, c => Assert.Equal("Simplified", c!.SceneObject.GetCustomProperty<string>(PlantEquipmentVisuals.DetailProperty)));
        Assert.Single(containers.Select(c => c!.Children[0].SceneObject.MeshBlueprint).Distinct(ReferenceEqualityComparer.Instance));

        // Explicit Detailed override still produces full geometry regardless of station count.
        var detailed = PlantSceneBuilder.BuildSceneObject(plant, library,
            options: new PlantVisualOptions { Resolver = new PlantModelMeshResolver(), DetailOverride = EquipmentDetailLevel.Detailed })!;
        var detailedBody = detailed.Children.First(c => c.Name.StartsWith("Conveyor 0 [", StringComparison.Ordinal));
        Assert.Equal(6, PlantEquipmentVisuals.FindParts(detailedBody).Count);
    }

    [Fact]
    public void StaticBatching_MergesSameMaterialPartsAcrossStations_AndSkipsHiddenLegacyBoxes()
    {
        var plant = BuildPlantWithStations("eq.conveyor.belt@1.0.0", 10, spacingMm: 5000f);
        var library = EquipmentLibrary.LoadDefault();
        var root = PlantSceneBuilder.BuildSceneObject(plant, library,
            options: new PlantVisualOptions { Resolver = new PlantModelMeshResolver(), DetailOverride = EquipmentDetailLevel.Detailed })!;
        var all = new List<SceneObjectViewModel>();
        CollectSceneObjects(new[] { root }, all);
        var sceneObjects = all.Select(vm => vm.SceneObject).ToList();

        int activeWithGeometry = sceneObjects.Count(o => o.Active && o.MeshBlueprint != null);
        int inactiveLegacyBoxes = sceneObjects.Count(o => !o.Active && o.MeshBlueprint != null);
        Assert.Equal(10, inactiveLegacyBoxes);              // one hidden legacy box per station body
        Assert.Equal(10 * 7, activeWithGeometry);           // 10 stations × (6 conveyor parts + 1 clearance pad)

        var plan = MeshBatcher.BuildPlan(sceneObjects);

        Assert.Equal(activeWithGeometry, plan.BatchedObjects);
        Assert.Empty(plan.Unbatched);
        Assert.True(plan.Batches.Count <= 8, $"expected ≤ 8 static batches (pads + 6 conveyor materials), got {plan.Batches.Count}");
        // Identical models share materials, so every batch merges geometry from all ten stations into one draw call.
        Assert.All(plan.Batches, b => Assert.Equal(10, b.SourceObjects));
        Assert.All(plan.Batches, b =>
        {
            Assert.True(b.Vertices.Length > 0);
            Assert.True(b.Indices.Length % 3 == 0);
            Assert.All(b.Indices, i => Assert.True(i < b.Vertices.Length));
        });
    }

    // ---------- ScenarioSceneGenerator ----------

    [Fact]
    public void Sync_PalletizingScenario_SharesGeometryBetweenIdenticalStations_AndKeepsMarkers()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-palletizing.json");
        var scene = new SceneService();
        var resolver = new PlantModelMeshResolver();
        var options = new PlantVisualOptions { Resolver = resolver, DetailOverride = EquipmentDetailLevel.Detailed };

        var first = ScenarioSceneGenerator.Sync(scene, scenario, library, options);
        Assert.True(first.IsValid);
        Assert.Equal(4, first.StationCount);
        Assert.Equal(3, resolver.BuildCount); // 3 distinct models in the palletizing fixture

        // Roller conveyors: two stations with the same model share MeshData references but own materials / transforms.
        var rollerBodies = first.StationIds
            .Select(id => ScenarioSceneGenerator.FindStationBody(scene, id)!)
            .Where(body =>
            {
                var parts = PlantEquipmentVisuals.FindParts(body);
                return parts.Count == 2 && parts[0].Name == "Rollers";
            })
            .ToList();
        Assert.Equal(2, rollerBodies.Count);
        var partsA = PlantEquipmentVisuals.FindParts(rollerBodies[0]);
        var partsB = PlantEquipmentVisuals.FindParts(rollerBodies[1]);
        for (int i = 0; i < 2; i++)
        {
            Assert.Same(partsA[i].SceneObject.MeshBlueprint, partsB[i].SceneObject.MeshBlueprint);
            Assert.NotSame(partsA[i].SceneObject.Material, partsB[i].SceneObject.Material);
            Assert.Equal(partsA[i].SceneObject.Material!.Albedo, partsB[i].SceneObject.Material!.Albedo);
            Assert.Equal(partsA[i].SceneObject.Material!.Roughness, partsB[i].SceneObject.Material!.Roughness);
        }
        foreach (var body in rollerBodies)
        {
            Assert.False(body.SceneObject.Active);
            var container = PlantEquipmentVisuals.FindContainer(body)!;
            // Nested model objects are tagged as generated and resolve back to the station (no SpecKind marker).
            string stationId = ScenarioSceneGenerator.GetStationId(body)!;
            Assert.True(ScenarioSceneGenerator.IsGeneratedObject(container));
            Assert.Equal(stationId, container.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker));
            Assert.Null(ScenarioSceneGenerator.GetSpecKind(container));
            Assert.All(container.Children, part =>
            {
                Assert.True(ScenarioSceneGenerator.IsGeneratedObject(part));
                Assert.Equal(stationId, ScenarioSceneGenerator.GetStationId(part));
                Assert.Null(ScenarioSceneGenerator.GetSpecKind(part));
                Assert.Same(body, ScenarioSceneGenerator.FindStationBodyFor(part));
                Assert.True(ScenarioSceneGenerator.IsEquipmentModelDescendant(part));
            });
            // Clones (scene undo snapshots / duplication) keep the nested parts and markers.
            var clone = body.Clone();
            Assert.Equal(2, PlantEquipmentVisuals.FindParts(clone).Count);
            Assert.Equal(stationId, ScenarioSceneGenerator.GetStationId(PlantEquipmentVisuals.FindParts(clone)[0]));
        }

        // Station roots still have exactly the legacy children (pad + body), so existing selectors keep working.
        foreach (var root in scene.SceneObjects.Where(ScenarioSceneGenerator.IsGeneratedObject))
        {
            Assert.All(root.Children, child => Assert.NotNull(ScenarioSceneGenerator.GetSpecKind(child)));
            Assert.True(root.Children.Count is 1 or 2);
        }

        // Re-sync: idempotent, no rebuilds.
        var second = ScenarioSceneGenerator.Sync(scene, scenario, library, options);
        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Updated);
        Assert.Equal(4, second.Unchanged);

        // Changing a station's model in place replaces only that station's nested container.
        var modified = scenario.Clone();
        var station = modified.Zones[0].Lines[0].Stations.First(s => s.ModelId == "eq.conveyor.roller@1.0.0");
        var bodyBefore = ScenarioSceneGenerator.FindStationBody(scene, station.Id)!;
        var containerBefore = PlantEquipmentVisuals.FindContainer(bodyBefore);
        station.ModelId = "eq.robot.palletizer@1.2.0";
        var third = ScenarioSceneGenerator.Sync(scene, modified, library, options);
        Assert.Equal(0, third.Added);
        Assert.Equal(1, third.Updated);
        Assert.Equal(3, third.Unchanged);
        var bodyAfter = ScenarioSceneGenerator.FindStationBody(scene, station.Id)!;
        Assert.Same(bodyBefore, bodyAfter);
        Assert.NotSame(containerBefore, PlantEquipmentVisuals.FindContainer(bodyAfter));
        Assert.Equal(5, PlantEquipmentVisuals.FindParts(bodyAfter).Count); // robot composite: 5 merged materials
    }

    [Fact]
    public void Sync_InspectionLineScenario_AllStations_HaveResolvedNestedVisuals()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-inspection-line.json");
        var scene = new SceneService();
        var resolver = new PlantModelMeshResolver();
        ScenarioSceneGenerator.Sync(scene, scenario, library, new PlantVisualOptions { Resolver = resolver });

        foreach (string id in new[] { "st_10", "st_20", "st_30", "st_40" })
        {
            var body = ScenarioSceneGenerator.FindStationBody(scene, id)!;
            var parts = PlantEquipmentVisuals.FindParts(body);
            Assert.NotEmpty(parts);
            Assert.False(body.SceneObject.Active);
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body.SceneObject.Material!.Albedo);
            Assert.All(parts, part => Assert.NotNull(part.SceneObject.MeshBlueprint));
        }
        var allParts = new[]
            {
                "st_10", "st_20", "st_30", "st_40"
            }
            .SelectMany(id => PlantEquipmentVisuals.FindParts(ScenarioSceneGenerator.FindStationBody(scene, id)!))
            .ToList();
        Assert.Contains(allParts, p => p.Name == "Conveyor_Belt");  // belt conveyor stand-in
        Assert.Contains(allParts, p => p.Name == "Gantry_Frame");   // vision station stand-in
        Assert.Contains(allParts, p => p.Name == "Chutes");         // delta sorter (builtin:equip/sorter-delta)
        Assert.Contains(allParts, p => p.Name == "Bins");
        Assert.Contains(allParts, p => p.Name == "SealingHead");    // carton packer (builtin:equip/packer-carton)
        Assert.Contains(allParts, p => p.Name == "Cartons");
        Assert.DoesNotContain(allParts, p => p.Name == "CategoryBand"); // no placeholder shells in the starter fixture
        Assert.DoesNotContain(allParts, p => p.Name == "Plinth");
        Assert.Equal(4, resolver.BuildCount); // 4 distinct models in the fixture
        Assert.All(allParts, p => Assert.NotEqual("PlantPlaceholder", p.SceneObject.Material!.Name));
    }

    // ---------- Playback recolouring with nested parts ----------

    [Fact]
    public void Playback_RecoloursEveryNestedModelPart_AndRestoresOriginals()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = LoadExample("scenario-palletizing.json");
        var scene = new SceneService();
        var sync = ScenarioSceneGenerator.Sync(scene, scenario, library, new PlantVisualOptions { DetailOverride = EquipmentDetailLevel.Detailed });
        string stationId = scenario.Zones[0].Lines[0].Stations.First(s => s.ModelId == "eq.conveyor.roller@1.0.0").Id;
        var body = ScenarioSceneGenerator.FindStationBody(scene, stationId)!;
        var parts = PlantEquipmentVisuals.FindParts(body);
        Assert.Equal(2, parts.Count);

        var originals = parts.Select(p => (
            Albedo: p.SceneObject.Material!.Albedo,
            Metallic: p.SceneObject.Material!.Metallic,
            Roughness: p.SceneObject.Material!.Roughness,
            Name: p.SceneObject.Material!.Name,
            Detail: p.SceneObject.Material!.Detail,
            Intensity: p.SceneObject.Material!.EmissiveIntensity)).ToList();
        var bodyOriginalAlbedo = body.SceneObject.Material!.Albedo;

        var log = PlaybackTestData.Log(
            PlaybackTestData.EventLine(0, SimEventTypes.MachineState, stationId, SimEventEntityTypes.Machine, "\"state\":\"processing\""),
            PlaybackTestData.EventLine(5, SimEventTypes.MachineState, stationId, SimEventEntityTypes.Machine, "\"state\":\"blocked\""));
        var engine = new PlaybackEngine(log, PlaybackLayout.FromPlant(sync.Plant!, library, scenario));

        var presenter = new PlaybackScenePresenter(scene);
        presenter.Enter();
        Assert.Contains(stationId, presenter.BoundStationIds);
        Assert.Equal(1 + parts.Count, presenter.BoundMaterialCount(stationId)); // legacy body material + nested parts

        presenter.ApplyFrame(engine.CurrentFrame, highlightBottlenecks: true, bottleneckStationIds: new[] { stationId });

        Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, body.SceneObject.Material!.Emissive);
        Assert.Equal(PlaybackScenePresenter.BottleneckEmissiveIntensity, body.SceneObject.Material!.EmissiveIntensity, 3);
        foreach (var part in parts)
        {
            var material = part.SceneObject.Material!;
            Assert.Equal(PlaybackScenePresenter.ProcessingColor, material.Albedo);
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, material.Emissive);
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissiveIntensity, material.EmissiveIntensity, 3);
            Assert.Equal("Playback_Processing", material.Name);
            Assert.Equal(SurfaceDetail.None, material.Detail); // flat detail → all parts of a state share one batch
            Assert.Equal(1f, material.DetailScale, 3);
            Assert.Equal(0.1f, material.Metallic, 3);
            Assert.Equal(0.55f, material.Roughness, 3);
        }

        // State change updates the nested parts again.
        engine.Seek(5);
        presenter.ApplyFrame(engine.CurrentFrame, highlightBottlenecks: false, bottleneckStationIds: null);
        foreach (var part in parts)
        {
            Assert.Equal(PlaybackScenePresenter.BlockedColor, part.SceneObject.Material!.Albedo);
            Assert.Equal("Playback_Blocked", part.SceneObject.Material!.Name);
            Assert.Equal(PlaybackScenePresenter.StateEmissiveIntensity, part.SceneObject.Material!.EmissiveIntensity, 3);
        }

        // Leaving playback restores every nested material, not only the body.
        presenter.RestoreAndClear();
        Assert.Empty(presenter.BoundStationIds);
        Assert.Equal(bodyOriginalAlbedo, body.SceneObject.Material!.Albedo);
        for (int i = 0; i < parts.Count; i++)
        {
            var material = parts[i].SceneObject.Material!;
            Assert.Equal(originals[i].Albedo, material.Albedo);
            Assert.Equal(originals[i].Metallic, material.Metallic, 3);
            Assert.Equal(originals[i].Roughness, material.Roughness, 3);
            Assert.Equal(originals[i].Name, material.Name);
            Assert.Equal(originals[i].Detail, material.Detail);
            Assert.Equal(originals[i].Intensity, material.EmissiveIntensity, 3);
        }
    }

    // ---------- MainViewModel wiring ----------

    [Fact]
    public void MainViewModel_PlantVisuals_ExposeSpatialIndexFitPlantAndStationHitMapping()
    {
        var vm = new MainViewModel(new SceneService());
        vm.ImportScenario(LoadExample("scenario-inspection-line.json"));

        var visualRoot = Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
        Assert.Equal(4, vm.GetPlantSpatialIndex().Count);
        Assert.Same(vm.GetPlantSpatialIndex(), vm.GetPlantSpatialIndex()); // cached until the plant changes

        // FitPlant uses the spatial bounds and raises the camera pose request.
        Assert.True(vm.FitPlantCommand.CanExecute(null));
        SceneCameraPreset? requested = null;
        vm.CameraPoseRequested += preset => requested = preset;
        vm.FitPlantCommand.Execute(null);
        Assert.NotNull(requested);
        var bounds = vm.GetPlantSpatialIndex().Bounds;
        Assert.InRange(requested!.Target.X, bounds.Min.X, bounds.Max.X);
        Assert.InRange(requested.Target.Z, bounds.Min.Z, bounds.Max.Z);
        Assert.True(requested.Distance > 6f);
        Assert.False(string.IsNullOrWhiteSpace(vm.CameraInfo));

        // Clicking a nested equipment part selects its station body (logical node).
        var body = visualRoot.Children.Single(c => PlantEquipmentVisuals.FindParts(c).Any(p => p.Name == "Conveyor_Frame"));
        var part = PlantEquipmentVisuals.FindParts(body).First();
        Assert.Same(body, vm.MapHitToSelectionTarget(part));
        Assert.Same(body, vm.MapHitToSelectionTarget(body));
        var userCube = vm.SceneService.AddCube("Cube");
        Assert.Same(userCube, vm.MapHitToSelectionTarget(userCube));
        Assert.Null(vm.MapHitToSelectionTarget(null));

        // Generated per-station sync keeps the nested parts and the spatial index in sync with moves.
        vm.SyncStationsFromPlantCommand.Execute(null);
        var generated = vm.SceneObjects.Where(ScenarioSceneGenerator.IsGeneratedObject).ToList();
        Assert.Equal(4, generated.Count);
        var stationBody = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!;
        var stationPart = PlantEquipmentVisuals.FindParts(stationBody).First();
        Assert.Same(stationBody, vm.MapHitToSelectionTarget(stationPart));
        var beforeCenter = vm.GetPlantSpatialIndex().Entries.Single(e => e.StationId == "st_10").Center;
        vm.Plant.SelectedNode = vm.Plant.FindNode("st_10");
        vm.Plant.StationInspector!.PosX += 2000f;
        var afterCenter = vm.GetPlantSpatialIndex().Entries.Single(e => e.StationId == "st_10").Center;
        Assert.Equal(beforeCenter.X + 2f, afterCenter.X, 3);
    }

    // ---------- localization ----------

    [Fact]
    public void NewVisualizationLocalizationKeys_ExistInBothLanguages_AndInTheMenu()
    {
        string root = FindRepoRoot();
        var en = LoadStrings(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml"));
        var zh = LoadStrings(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.zh-CN.axaml"));

        var keys = new[]
        {
            "MenuToggleCadReference", "MenuFitPlant", "VmCadReferenceLoaded", "VmCadReferenceMissing",
            "VmCadReferenceShown", "VmCadReferenceHidden", "VmPlantFramed", "CadReferenceRootName"
        };
        foreach (string key in keys)
        {
            Assert.True(en.TryGetValue(key, out var enText) && !string.IsNullOrWhiteSpace(enText), $"Missing EN string '{key}'");
            Assert.True(zh.TryGetValue(key, out var zhText) && !string.IsNullOrWhiteSpace(zhText), $"Missing zh-CN string '{key}'");
        }
        Assert.Equal("显示/隐藏 CAD 参考模型", zh["MenuToggleCadReference"]);

        string menu = File.ReadAllText(Path.Combine(root, "VirtualPathCore", "Views", "Components", "AppMenu.axaml"));
        Assert.Contains("DynamicResource MenuToggleCadReference", menu);
        Assert.Contains("Binding ToggleCadReferenceCommand", menu);
        Assert.Contains("DynamicResource MenuFitPlant", menu);
        Assert.Contains("Binding FitPlantCommand", menu);
    }

    private static void AssertVector(Vector3D<float> expected, Vector3D<float> actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate the repository root from " + AppContext.BaseDirectory);
    }

    private static Dictionary<string, string> LoadStrings(string path)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in XDocument.Load(path).Descendants().Where(e => e.Name.LocalName == "String"))
        {
            string? key = element.Attribute(x + "Key")?.Value;
            if (key != null) result[key] = element.Value;
        }
        return result;
    }
}
