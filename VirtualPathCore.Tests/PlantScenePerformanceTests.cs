using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;
using Xunit.Abstractions;

namespace VirtualPathCore.Tests;

/// <summary>
/// Headless performance / allocation-shape checks for a 300-station synthetic Scenario v1 document:
/// generation time bound, auto LOD (simplified silhouettes), geometry sharing between identical models,
/// static batching of the generated visuals and spatial index queries.
/// </summary>
public class PlantScenePerformanceTests
{
    private const int StationCount = 300;
    private static readonly string[] Models =
    {
        "eq.conveyor.belt@1.0.0",      // builtin:scene/inspection-line (resolved)
        "eq.conveyor.roller@1.0.0",    // builtin:part/roller (resolved composite)
        "eq.vision.station@1.0.0",     // builtin:scene/inspection-line (resolved, different category)
        "eq.robot.palletizer@1.2.0",   // builtin:scene/palletizing (resolved)
        "eq.cnc.vmc850@1.2.0",         // builtin:placeholder/cnc-vmc850 (placeholder shell)
        "eq.cnc.lathe@2.1.0"           // builtin:placeholder/cnc-lathe (placeholder shell)
    };

    private readonly ITestOutputHelper _output;

    public PlantScenePerformanceTests(ITestOutputHelper output)
    {
        _output = output;
    }

    /// <summary>Build a 300-station Scenario v1 document and round-trip it through the Scenario JSON contract.</summary>
    private static ScenarioV1 BuildSyntheticScenario(EquipmentLibrary library)
    {
        var scenario = new ScenarioV1
        {
            ScenarioId = "scn_perf_300",
            Name = "300 station synthetic line",
            Zones = new List<ScenarioZone>()
        };
        var line = new ScenarioLine { Id = "line_1", Name = "Line A", Stations = new List<ScenarioStation>() };
        scenario.Zones.Add(new ScenarioZone { Id = "zone_1", Name = "Hall", Lines = new List<ScenarioLine> { line } });

        for (int i = 0; i < StationCount; i++)
        {
            var model = library.Find(Models[i % Models.Length])!;
            int col = i % 4, row = i / 4;
            line.Stations.Add(new ScenarioStation
            {
                Id = $"st_{i:000}",
                Name = $"Station {i:000}",
                ModelId = model.Id,
                Transform = new ScenarioTransform
                {
                    Pos = new Vector3D<float>(col * 6000f, 0f, row * 6000f),
                    RotY = (i % 4) * 90f
                },
                Footprint = new ScenarioFootprint
                {
                    Size = new Vector2D<float>(model.Footprint.Width, model.Footprint.Depth),
                    Clearance = 600f
                },
                Process = new StationProcess
                {
                    CycleTime = ProcessTimeDistribution.Constant(30.0)
                }
            });
        }
        // Round-trip through JSON so the test really starts from a synthetic Scenario v1 document.
        return ScenarioV1Json.Parse(ScenarioV1Json.Serialize(scenario));
    }

    private static void CollectSceneObjects(IEnumerable<SceneObjectViewModel> roots, List<SceneObjectViewModel> output)
    {
        foreach (var vm in roots)
        {
            output.Add(vm);
            if (vm.Children.Count > 0) CollectSceneObjects(vm.Children, output);
        }
    }

    [Fact]
    public void Generate_300StationScenario_AutoLodIsFast_UsesSimplifiedSilhouettes_AndSharesGeometry()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = BuildSyntheticScenario(library);
        Assert.Equal(StationCount, scenario.Zones[0].Lines[0].Stations.Count);

        var scene = new SceneService();
        var resolver = new PlantModelMeshResolver();
        var options = new PlantVisualOptions { Resolver = resolver };

        var sw = Stopwatch.StartNew();
        var result = ScenarioSceneGenerator.Sync(scene, scenario, library, options);
        sw.Stop();
        _output.WriteLine($"300-station auto-LOD sync: {sw.Elapsed.TotalMilliseconds:F1} ms, {scene.SceneObjects.Count} roots, resolver builds {resolver.BuildCount}");

        Assert.True(result.IsValid);
        Assert.Equal(StationCount, result.StationCount);
        Assert.Equal(StationCount, result.Added);
        Assert.Equal(0, result.Updated);
        Assert.Equal(0, result.Removed);
        Assert.Equal(StationCount, scene.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"300-station generation took {sw.Elapsed.TotalMilliseconds:F0} ms");

        // 300 > DetailedStationLimit (80) → auto LOD picks the single-part silhouette descriptor per model.
        Assert.Equal(Models.Length, resolver.BuildCount);

        var objects = new List<SceneObjectViewModel>();
        CollectSceneObjects(scene.SceneObjects, objects);
        // Per station: root hub + clearance pad + body anchor + model container + 1 silhouette part.
        Assert.Equal(StationCount * 5, objects.Count);

        var bodies = result.StationIds.Select(id => ScenarioSceneGenerator.FindStationBody(scene, id)!).ToList();
        Assert.Equal(StationCount, bodies.Count);
        Assert.All(bodies, body =>
        {
            Assert.False(body.SceneObject.Active); // legacy box hidden
            var container = PlantEquipmentVisuals.FindContainer(body)!;
            Assert.Equal("Simplified", container.SceneObject.GetCustomProperty<string>(PlantEquipmentVisuals.DetailProperty));
            var part = Assert.Single(container.Children);
            Assert.Equal("Silhouette", part.Name);
            Assert.Equal(EquipmentDetailLevel.Simplified, resolver.Resolve(body.ScenarioModelId(), library, EquipmentDetailLevel.Simplified).Detail);
        });

        // Geometry sharing: 300 silhouette parts reference exactly 6 MeshData instances (one per model).
        var silhouetteMeshes = bodies.Select(b => PlantEquipmentVisuals.FindParts(b)[0].SceneObject.MeshBlueprint).ToList();
        Assert.Equal(Models.Length, silhouetteMeshes.Distinct(ReferenceEqualityComparer.Instance).Count());
        for (int m = 0; m < Models.Length; m++)
        {
            var refs = bodies.Where((_, i) => i % Models.Length == m).Select(b => PlantEquipmentVisuals.FindParts(b)[0].SceneObject.MeshBlueprint).ToList();
            Assert.All(refs, mesh => Assert.Same(refs[0], mesh));
        }

        // Simplified scene is batch friendly: 300 silhouette parts collapse into 4 colour batches (conveyor,
        // inspection, robotics, placeholder-machining) plus 1 clearance-pad batch of 300 stations.
        var sceneObjects = objects.Select(vm => vm.SceneObject).ToList();
        var plan = MeshBatcher.BuildPlan(sceneObjects);
        Assert.Equal(StationCount * 2, plan.BatchedObjects);
        Assert.Empty(plan.Unbatched);
        Assert.Equal(5, plan.Batches.Count);
        Assert.Contains(plan.Batches, b => b.SourceObjects == StationCount);           // clearance pads
        Assert.Equal(StationCount, plan.Batches.Where(b => b.SourceObjects != StationCount).Sum(b => b.SourceObjects)); // silhouettes
        Assert.All(plan.Batches, b => Assert.True(b.SourceObjects >= 50));

        // Re-sync is idempotent and cheap.
        sw.Restart();
        var second = ScenarioSceneGenerator.Sync(scene, scenario, library, options);
        sw.Stop();
        _output.WriteLine($"300-station idempotent re-sync: {sw.Elapsed.TotalMilliseconds:F1} ms");
        Assert.Equal(0, second.Added);
        Assert.Equal(0, second.Updated);
        Assert.Equal(StationCount, second.Unchanged);
        Assert.Equal(0, second.Removed);
        Assert.Equal(Models.Length, resolver.BuildCount); // no rebuilds
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"300-station re-sync took {sw.Elapsed.TotalMilliseconds:F0} ms");
    }

    [Fact]
    public void Generate_300StationScenario_ForcedDetailed_ReusesModelMeshesAcrossStations()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = BuildSyntheticScenario(library);
        var scene = new SceneService();
        var resolver = new PlantModelMeshResolver();
        var options = new PlantVisualOptions { Resolver = resolver, DetailOverride = EquipmentDetailLevel.Detailed };

        var sw = Stopwatch.StartNew();
        var result = ScenarioSceneGenerator.Sync(scene, scenario, library, options);
        sw.Stop();

        Assert.True(result.IsValid);
        Assert.Equal(StationCount, result.StationCount);
        Assert.Equal(Models.Length, resolver.BuildCount);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(5), $"forced-detailed 300-station generation took {sw.Elapsed.TotalMilliseconds:F0} ms");

        var descriptors = Models.Select(id => resolver.Resolve(library.Find(id)!)).ToList();
        Assert.Equal(Models.Length, descriptors.Select(d => d.CacheKey).Distinct().Count());
        int expectedPartObjects = 0;
        for (int i = 0; i < StationCount; i++)
            expectedPartObjects += descriptors[i % Models.Length].Parts.Count;

        var objects = new List<SceneObjectViewModel>();
        CollectSceneObjects(scene.SceneObjects, objects);
        var partObjects = objects.Where(PlantEquipmentVisuals.IsModelPart).ToList();
        Assert.Equal(expectedPartObjects, partObjects.Count);
        // Objects: 300 roots + 300 pads + 300 bodies + 300 containers + one object per part.
        Assert.Equal(StationCount * 4 + expectedPartObjects, objects.Count);

        // Every part object shares the descriptor's MeshData instance: no duplicate mesh allocations per station.
        var distinctMeshes = new HashSet<MeshData>(ReferenceEqualityComparer.Instance);
        foreach (var part in partObjects)
        {
            Assert.NotNull(part.SceneObject.MeshBlueprint);
            distinctMeshes.Add(part.SceneObject.MeshBlueprint!);
            Assert.NotNull(part.SceneObject.Material);
        }
        int expectedDistinctMeshes = descriptors.Sum(d => d.Parts.Count);
        Assert.Equal(expectedDistinctMeshes, distinctMeshes.Count);

        // Spot check per model: all stations of a model hold reference-identical part geometry, distinct materials.
        for (int m = 0; m < Models.Length; m++)
        {
            var stations = result.StationIds.Where((_, i) => i % Models.Length == m).ToList();
            Assert.Equal(StationCount / Models.Length, stations.Count);
            var first = PlantEquipmentVisuals.FindParts(ScenarioSceneGenerator.FindStationBody(scene, stations[0])!);
            Assert.Equal(descriptors[m].Parts.Count, first.Count);
            foreach (string stationId in stations.Skip(1))
            {
                var parts = PlantEquipmentVisuals.FindParts(ScenarioSceneGenerator.FindStationBody(scene, stationId)!);
                Assert.Equal(first.Count, parts.Count);
                for (int p = 0; p < first.Count; p++)
                    Assert.Same(first[p].SceneObject.MeshBlueprint, parts[p].SceneObject.MeshBlueprint);
            }
        }

        long totalTriangles = descriptors.Sum(d => d.TriangleCount);
        _output.WriteLine($"forced-detailed 300-station sync: {sw.Elapsed.TotalMilliseconds:F1} ms, {partObjects.Count} part objects, {distinctMeshes.Count} distinct meshes (descriptor triangles for {Models.Length} models: {totalTriangles})");
    }

    [Fact]
    public void SpatialIndex_On300StationPlant_HandlesHoverAndRayQueriesQuickly()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = BuildSyntheticScenario(library);
        var sync = ScenarioSceneGenerator.Sync(new SceneService(), scenario, library,
            new PlantVisualOptions { Resolver = new PlantModelMeshResolver() });
        PlantLayout plant = sync.Plant!;

        var sw = Stopwatch.StartNew();
        var index = PlantSpatialIndex.FromPlant(plant, library);
        sw.Stop();
        Assert.Equal(StationCount, index.Count);
        _output.WriteLine($"spatial index build (300 stations, cell {index.CellSize} m): {sw.Elapsed.TotalMilliseconds:F1} ms, {index.CellCount} cells");
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"index build took {sw.Elapsed.TotalMilliseconds:F0} ms");

        // Every station centre resolves to its own station id.
        foreach (var entry in index.Entries)
            Assert.Equal(entry.StationId, index.PointInStation(entry.Center)?.StationId);

        // Bounds cover every station footprint and fit inside a reasonable camera framing.
        var bounds = index.Bounds;
        var size = bounds.Max - bounds.Min;
        _output.WriteLine($"plant bounds: {size.X:F1} × {size.Y:F1} × {size.Z:F1} m");
        Assert.True(size.X > 10f && size.Z > 100f);
        Assert.True(size.Y >= 2.4f); // tallest model in the mix (robot 2.4 m)
        Assert.All(index.Entries, e => Assert.True(e.Center.X >= bounds.Min.X && e.Center.X <= bounds.Max.X));

        // Sweep hover points along the whole 450 m line (40 columns across × 90 rows down); every station must be reachable.
        var found = new HashSet<string>(StringComparer.Ordinal);
        sw.Restart();
        for (int i = 0; i < 3600; i++)
        {
            float x = -3f + (i % 40) * 0.7f;
            float z = -3f + (i / 40) * 5.1f;
            foreach (var hit in index.QueryRadius(new Vector3D<float>(x, 0f, z), 3.5f))
                found.Add(hit.StationId);
            var pointHit = index.PointInStation(new Vector3D<float>(x, 0f, z));
            if (pointHit != null) found.Add(pointHit.StationId);
            if (index.TryRaycastNearest(new Vector3D<float>(-10f, 1f, z), new Vector3D<float>(1f, 0f, 0f), out var ray))
                found.Add(ray.Entry.StationId);
        }
        sw.Stop();
        _output.WriteLine($"3600 hover sweeps + rays over 300 stations: {sw.Elapsed.TotalMilliseconds:F1} ms ({found.Count} stations reached)");
        Assert.Equal(StationCount, found.Count);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"query sweep took {sw.Elapsed.TotalMilliseconds:F0} ms");

        // LOD targets built from the index match the station count and stay deterministic.
        var targets = PlantLodPolicy.TargetsFrom(index);
        Assert.Equal(StationCount, targets.Count);
        var decisions = PlantLodPolicy.DecideAll(new Vector3D<float>(20f, 30f, 100f), targets);
        Assert.Equal(StationCount, decisions.Decisions.Count);
        Assert.Equal(StationCount, decisions.DetailedCount + decisions.SimplifiedCount + decisions.CulledCount);
        _output.WriteLine($"LOD from (20,30,100): {decisions.DetailedCount} detailed, {decisions.SimplifiedCount} simplified, {decisions.CulledCount} culled, {decisions.LabelCount} labels");
        Assert.True(decisions.CulledCount > 0); // the far end of the 550 m line is culled
    }
}

internal static class ScenarioStationTestExtensions
{
    /// <summary>Model id stored on a generated station body's container (helper for readability in assertions).</summary>
    public static string ScenarioModelId(this SceneObjectViewModel body)
        => PlantEquipmentVisuals.FindContainer(body)?.SceneObject.GetCustomProperty<string>(PlantEquipmentVisuals.ModelIdProperty) ?? "";
}
