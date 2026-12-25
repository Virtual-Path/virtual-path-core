using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using Xunit;

namespace VirtualPathCore.Tests;

public class ScenarioV1InteropTests
{
    private static readonly string[] ExampleFiles =
    {
        "scenario-inspection-line.json",
        "scenario-palletizing.json",
        "scenario-machining.json"
    };

    private static string FixturePath(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "contracts", fileName);
        Assert.True(File.Exists(path), $"Missing contract fixture: {path}");
        return path;
    }

    private static IEnumerable<ScenarioStation> AllStations(ScenarioV1 scenario)
        => scenario.Zones.SelectMany(z => z.Lines).SelectMany(l => l.Stations);

    // ---------- parsing ----------

    [Fact]
    public void Parse_InspectionLineExample_ExposesScenarioV1Fields()
    {
        var scenario = ScenarioV1Json.Load(FixturePath("scenario-inspection-line.json"));

        Assert.Equal("1.0", scenario.SchemaVersion);
        Assert.Equal("scn_inspection_line", scenario.ScenarioId);
        Assert.Equal("检测线 A 方案", scenario.Name);
        Assert.Contains("视觉检测", scenario.Description);
        Assert.Equal("mm", scenario.Units.Length);
        Assert.Equal("s", scenario.Units.Time);
        Assert.Equal("Y", scenario.Units.UpAxis);

        var zone = Assert.Single(scenario.Zones);
        Assert.Equal("zone_1", zone.Id);
        Assert.Equal("检测车间", zone.Name);
        var line = Assert.Single(zone.Lines);
        Assert.Equal("line_1", line.Id);
        Assert.Equal("检测线 A", line.Name);
        Assert.Equal(4, line.Stations.Count);
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, line.Stations.Select(s => s.Id).ToArray());

        var st10 = line.Stations[0];
        Assert.Equal("上料输送", st10.Name);
        Assert.Equal("eq.conveyor.belt@1.0.0", st10.ModelId);
        Assert.Equal(new Vector3D<float>(2000, 0, 5000), st10.Transform.Pos);
        Assert.Equal(0f, st10.Transform.RotationY);
        Assert.Equal(1f, st10.Transform.EffectiveScale);
        Assert.Equal(new Vector2D<float>(3000, 900), st10.Footprint.Size);
        Assert.Equal(600f, st10.Footprint.EffectiveClearance);
        Assert.Equal("constant", st10.Process.CycleTime!.Dist);
        Assert.Equal(8, st10.Process.CycleTime.Value);
        Assert.Null(st10.Process.Setup);
        Assert.Null(st10.Process.Mtbf);
        Assert.Null(st10.Process.Mttr);
        Assert.Null(st10.Process.ScrapRate);
        Assert.Equal(20, st10.Buffer!.Out!.Capacity);
        Assert.Null(st10.Buffer.In);
        Assert.Null(st10.Tags);

        var st20 = line.Stations[1];
        Assert.Equal("eq.vision.station@1.0.0", st20.ModelId);
        Assert.Equal(new Vector3D<float>(5600, 0, 5000), st20.Transform.Pos);
        Assert.Equal(new Vector2D<float>(1200, 1200), st20.Footprint.Size);
        Assert.Equal(800f, st20.Footprint.Clearance);
        Assert.Equal("triangular", st20.Process.CycleTime!.Dist);
        Assert.Equal((5.0, 6.0, 9.0), (st20.Process.CycleTime.Min!.Value, st20.Process.CycleTime.Mode!.Value, st20.Process.CycleTime.Max!.Value));
        Assert.Equal(36000, st20.Process.Mtbf);
        Assert.Equal(600, st20.Process.Mttr);
        Assert.Equal(10, st20.Buffer!.In!.Capacity);
        Assert.Equal(10, st20.Buffer.Out!.Capacity);
        Assert.Equal(new[] { "vision", "quality-gate" }, st20.Tags);

        var st30 = line.Stations[2];
        Assert.Equal("eq.sorter.delta@1.0.0", st30.ModelId);
        Assert.Equal("triangular", st30.Process.CycleTime!.Dist);
        Assert.Equal((4.0, 5.0, 7.0), (st30.Process.CycleTime.Min!.Value, st30.Process.CycleTime.Mode!.Value, st30.Process.CycleTime.Max!.Value));
        Assert.Null(st30.Process.Setup);
        Assert.Null(st30.Buffer);
        Assert.Null(st30.Tags);

        var st40 = line.Stations[3];
        Assert.Equal("eq.packer.carton@1.0.0", st40.ModelId);
        Assert.Equal("normal", st40.Process.CycleTime!.Dist);
        Assert.Equal(12, st40.Process.CycleTime.Mean);
        Assert.Equal(2, st40.Process.CycleTime.StdDev);
        Assert.Equal(8, st40.Process.CycleTime.Min);
        Assert.Equal(20, st40.Process.CycleTime.Max);
        Assert.Equal(120, st40.Process.Setup);

        var product = Assert.Single(scenario.Products);
        Assert.Equal("p_A", product.Id);
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, product.Route);
        Assert.Equal(new[] { "mat_housing", "mat_label" }, product.Bom);

        Assert.Equal(2, scenario.Orders.Count);
        Assert.Equal(("wo_001", "p_A", 120, 0.0, 28000.0, (int?)5), (scenario.Orders[0].Id, scenario.Orders[0].ProductId, scenario.Orders[0].Qty, scenario.Orders[0].ReleaseAt!.Value, scenario.Orders[0].DueAt!.Value, scenario.Orders[0].Priority));
        Assert.Equal(("wo_002", 80, 12000.0, 28800.0, (int?)1), (scenario.Orders[1].Id, scenario.Orders[1].Qty, scenario.Orders[1].ReleaseAt!.Value, scenario.Orders[1].DueAt!.Value, scenario.Orders[1].Priority));

        var shift = Assert.Single(scenario.Shifts);
        Assert.Equal(("shift_day", 0.0, 28800.0), (shift.Id, shift.Start, shift.End));
        var @break = Assert.Single(shift.Breaks!);
        Assert.Equal((14400.0, 15000.0), (@break.Start, @break.End));

        Assert.Equal(2, scenario.Aisles!.Count);
        Assert.Equal(("aisle_1", 1600.0, (double?)1500), (scenario.Aisles[0].Id, scenario.Aisles[0].Width, scenario.Aisles[0].MinWidth));
        Assert.Equal(("aisle_2", 1400.0, (double?)1200), (scenario.Aisles[1].Id, scenario.Aisles[1].Width, scenario.Aisles[1].MinWidth));

        Assert.Equal(3, scenario.Connections!.Count);
        Assert.Equal(("st_10", "st_20", "conveyor", (double?)2), (scenario.Connections[0].From, scenario.Connections[0].To, scenario.Connections[0].Type, scenario.Connections[0].TravelTime));
        Assert.Equal(("st_30", "st_40", "conveyor", (double?)3), (scenario.Connections[2].From, scenario.Connections[2].To, scenario.Connections[2].Type, scenario.Connections[2].TravelTime));

        Assert.Equal(28800, scenario.Simulation.Horizon);
        Assert.Equal(1800, scenario.Simulation.Warmup);
        Assert.Equal(new[] { 1, 2, 3 }, scenario.Simulation.Seeds);
        Assert.Equal("standard", scenario.Simulation.Detail);

        Assert.Equal("Virtual Path", scenario.Metadata!.Author);
        Assert.Equal("2026-12-25T00:00:00Z", scenario.Metadata.CreatedAt);
        Assert.False(string.IsNullOrWhiteSpace(scenario.Metadata.Notes));
    }

    [Fact]
    public void Parse_PalletizingAndMachiningExamples_PreserveDistributionsBuffersAndConnections()
    {
        var palletizing = ScenarioV1Json.Load(FixturePath("scenario-palletizing.json"));
        Assert.Equal("scn_palletizing_cell", palletizing.ScenarioId);
        var palStations = AllStations(palletizing).ToList();
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, palStations.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { "eq.conveyor.roller@1.0.0", "eq.robot.palletizer@1.2.0", "eq.wrapper.stretch@1.0.0", "eq.conveyor.roller@1.0.0" }, palStations.Select(s => s.ModelId).ToArray());

        var robot = palStations[1];
        Assert.Equal(new Vector3D<float>(6000, 0, 4000), robot.Transform.Pos);
        Assert.Equal(90f, robot.Transform.RotationY);
        Assert.Equal(new Vector2D<float>(2600, 2600), robot.Footprint.Size);
        Assert.Equal(1200f, robot.Footprint.Clearance);
        Assert.Equal("triangular", robot.Process.CycleTime!.Dist);
        Assert.Equal((14.0, 16.0, 22.0), (robot.Process.CycleTime.Min!.Value, robot.Process.CycleTime.Mode!.Value, robot.Process.CycleTime.Max!.Value));
        Assert.Equal(180, robot.Process.Setup);
        Assert.Equal(48000, robot.Process.Mtbf);
        Assert.Equal(1200, robot.Process.Mttr);
        Assert.Equal(6, robot.Buffer!.In!.Capacity);
        Assert.Null(robot.Buffer.Out);

        Assert.Equal("constant", palStations[0].Process!.CycleTime!.Dist);
        Assert.Equal(6, palStations[0].Process!.CycleTime!.Value);
        Assert.Equal(12, palStations[0].Buffer!.Out!.Capacity);
        Assert.Null(palStations[0].Buffer!.In);
        var wrapper = palStations[2];
        Assert.Equal(new Vector2D<float>(2000, 2000), wrapper.Footprint.Size);
        Assert.Equal("triangular", wrapper.Process.CycleTime!.Dist);
        Assert.Equal(20, wrapper.Process.CycleTime.Min);
        Assert.Equal(24, wrapper.Process.CycleTime.Mode);
        Assert.Equal(30, wrapper.Process.CycleTime.Max);

        Assert.Equal(new[] { "conveyor", "agv", "conveyor" }, palletizing.Connections!.Select(c => c.Type).ToArray());
        Assert.Equal(new[] { 3.0, 5.0, 3.0 }, palletizing.Connections!.Select(c => c.TravelTime!.Value).ToArray());
        Assert.Equal(("aisle_1", 1800.0, (double?)1600), (palletizing.Aisles![0].Id, palletizing.Aisles[0].Width, palletizing.Aisles[0].MinWidth));
        Assert.Equal(new[] { 11, 12 }, palletizing.Simulation.Seeds);
        Assert.Equal(1800, palletizing.Simulation.Warmup);
        Assert.Equal(2, palletizing.Orders.Count);
        Assert.Equal(0, palletizing.Orders[0].ReleaseAt);
        Assert.Null(palletizing.Orders[0].Priority);
        Assert.Equal(14400, palletizing.Orders[1].ReleaseAt);
        Assert.Null(palletizing.Metadata!.Notes);

        var machining = ScenarioV1Json.Load(FixturePath("scenario-machining.json"));
        Assert.Equal("scn_machining_cell", machining.ScenarioId);
        var machStations = AllStations(machining).ToList();
        Assert.Equal(new[] { "eq.cnc.lathe@2.1.0", "eq.cnc.vmc850@1.2.0", "eq.washer.ultrasonic@1.0.0", "eq.marker.laser@1.0.0" }, machStations.Select(s => s.ModelId).ToArray());

        var lathe = machStations[0];
        Assert.Equal("lognormal", lathe.Process.CycleTime!.Dist);
        Assert.Equal(4.1, lathe.Process.CycleTime.Mu);
        Assert.Equal(0.15, lathe.Process.CycleTime.Sigma);
        Assert.Equal(420, lathe.Process.Setup);
        Assert.Equal(28800, lathe.Process.Mtbf);
        Assert.Equal(1200, lathe.Process.Mttr);
        Assert.Equal(0.01, lathe.Process.ScrapRate);
        Assert.Equal((8, 4), (lathe.Buffer!.In!.Capacity, lathe.Buffer.Out!.Capacity));

        var vmc = machStations[1];
        Assert.Equal(new Vector2D<float>(2400, 2200), vmc.Footprint.Size);
        Assert.Equal(1000f, vmc.Footprint.Clearance);
        Assert.Equal("triangular", vmc.Process.CycleTime!.Dist);
        Assert.Equal((55.0, 65.0, 80.0), (vmc.Process.CycleTime.Min!.Value, vmc.Process.CycleTime.Mode!.Value, vmc.Process.CycleTime.Max!.Value));
        Assert.Equal(600, vmc.Process.Setup);
        Assert.Equal(0.015, vmc.Process.ScrapRate);

        var washer = machStations[2];
        Assert.Equal("normal", washer.Process.CycleTime!.Dist);
        Assert.Equal(25, washer.Process.CycleTime.Mean);
        Assert.Equal(3, washer.Process.CycleTime.StdDev);
        Assert.Equal(18, washer.Process.CycleTime.Min);
        Assert.Equal(35, washer.Process.CycleTime.Max);
        Assert.Equal(6, washer.Buffer!.In!.Capacity);
        Assert.Null(washer.Buffer.Out);
        Assert.Null(washer.Process.Setup);

        var marker = machStations[3];
        Assert.Equal("constant", marker.Process.CycleTime!.Dist);
        Assert.Equal(5, marker.Process.CycleTime.Value);
        Assert.Null(marker.Process.Setup);
        Assert.Null(marker.Buffer);

        Assert.Equal(new[] { "p_SHAFT", "p_FLANGE" }, machining.Products.Select(p => p.Id).ToArray());
        Assert.All(machining.Products, p => Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, p.Route));
        Assert.Equal(new[] { "mat_bar_45steel" }, machining.Products[0].Bom);
        Assert.Equal(new[] { "mat_forging" }, machining.Products[1].Bom);
        Assert.Equal(new[] { 3, 2, 1 }, machining.Orders.Select(o => o.Priority!.Value).ToArray());
        Assert.Equal(2, machining.Shifts.Count);
        Assert.Equal(("shift_a", 0.0, 14400.0), (machining.Shifts[0].Id, machining.Shifts[0].Start, machining.Shifts[0].End));
        Assert.Equal(("shift_b", 15000.0, 28800.0), (machining.Shifts[1].Id, machining.Shifts[1].Start, machining.Shifts[1].End));
        Assert.Equal(new[] { 7200.0, 7500.0 }, new[] { machining.Shifts[0].Breaks![0].Start, machining.Shifts[0].Breaks![0].End });
        Assert.Equal(new[] { "conveyor", "conveyor", "manual" }, machining.Connections!.Select(c => c.Type).ToArray());
        Assert.Equal(new[] { 101, 102, 103 }, machining.Simulation.Seeds);
        Assert.Equal(3600, machining.Simulation.Warmup);
        Assert.Equal(2, machining.Aisles!.Count);
        Assert.False(string.IsNullOrWhiteSpace(machining.Metadata!.Notes));
    }

    // ---------- round-trip ----------

    [Theory]
    [InlineData("scenario-inspection-line.json")]
    [InlineData("scenario-palletizing.json")]
    [InlineData("scenario-machining.json")]
    public void RoundTrip_Example_PreservesEveryFieldAndAbsentOptional(string fileName)
    {
        string original = File.ReadAllText(FixturePath(fileName));
        var parsed = ScenarioV1Json.Parse(original);
        string written = ScenarioV1Json.Serialize(parsed);

        // Semantic JSON equality: identical property sets (absent optionals stay absent, no invented default
        // fields), identical array lengths, values and strings (including non-ASCII names).
        AssertJsonEquivalent(original, written);

        // Serialization is stable across another parse/serialize pass.
        var reparsed = ScenarioV1Json.Parse(written);
        string writtenAgain = ScenarioV1Json.Serialize(reparsed);
        Assert.Equal(written, writtenAgain);
        Assert.Equal(parsed.ScenarioId, reparsed.ScenarioId);
        Assert.Equal(AllStations(parsed).Select(s => s.ModelId), AllStations(reparsed).Select(s => s.ModelId));
    }

    [Fact]
    public void RoundTrip_Palletizing_KeepsAbsentOptionalsAbsent()
    {
        string written = ScenarioV1Json.Serialize(ScenarioV1Json.Load(FixturePath("scenario-palletizing.json")));
        using var doc = JsonDocument.Parse(written);
        var root = doc.RootElement;

        var st10 = root.GetProperty("zones")[0].GetProperty("lines")[0].GetProperty("stations")[0];
        Assert.True(st10.GetProperty("buffer").TryGetProperty("out", out _));
        Assert.False(st10.GetProperty("buffer").TryGetProperty("in", out _));
        Assert.False(st10.TryGetProperty("tags", out _));
        Assert.False(st10.TryGetProperty("equipment", out _)); // plant-only field never leaks into Scenario JSON
        var process = st10.GetProperty("process");
        Assert.Equal("constant", process.GetProperty("cycleTime").GetProperty("dist").GetString());
        Assert.Equal(6, process.GetProperty("cycleTime").GetProperty("value").GetDouble());
        Assert.False(process.TryGetProperty("setup", out _));
        Assert.False(process.TryGetProperty("mtbf", out _));
        Assert.False(process.TryGetProperty("scrapRate", out _));
        // transform omits the optional scale default and keeps the explicit rotY.
        Assert.False(st10.GetProperty("transform").TryGetProperty("scale", out _));
        Assert.Equal(0, st10.GetProperty("transform").GetProperty("rotY").GetDouble());

        var order = root.GetProperty("orders")[0];
        Assert.Equal("wo_101", order.GetProperty("id").GetString());
        Assert.Equal(0, order.GetProperty("releaseAt").GetDouble());
        Assert.False(order.TryGetProperty("priority", out _));

        var metadata = root.GetProperty("metadata");
        Assert.Equal("Virtual Path", metadata.GetProperty("author").GetString());
        Assert.False(metadata.TryGetProperty("notes", out _));
        Assert.Equal("standard", root.GetProperty("simulation").GetProperty("detail").GetString());
        Assert.Equal("agv", root.GetProperty("connections")[1].GetProperty("type").GetString());
    }

    [Fact]
    public void Parse_RejectsUnknownPropertiesAndMissingFiles()
    {
        string unknownProperty = "{\"schemaVersion\":\"1.0\",\"scenarioId\":\"scn_x\",\"name\":\"X\",\"units\":{\"length\":\"mm\",\"time\":\"s\",\"upAxis\":\"Y\"},\"zones\":[],\"products\":[],\"orders\":[],\"shifts\":[],\"simulation\":{\"horizon\":1,\"seeds\":[1]},\"typoField\":true}";
        Assert.Throws<InvalidDataException>(() => ScenarioV1Json.Parse(unknownProperty));
        Assert.Throws<InvalidDataException>(() => ScenarioV1Json.Parse(""));
        Assert.Throws<InvalidDataException>(() => ScenarioV1Json.Parse("{ not json"));
        Assert.Throws<FileNotFoundException>(() => ScenarioV1Json.Load(Path.Combine(AppContext.BaseDirectory, "contracts", "missing.json")));
    }

    // ---------- scenario → plant mapping ----------

    [Fact]
    public void Map_AllExamples_ToPlantHierarchy_ResolvesModelsAndPreservesGeometry()
    {
        var library = EquipmentLibrary.LoadDefault();
        var expectedIds = new[] { "st_10", "st_20", "st_30", "st_40" };

        foreach (string file in ExampleFiles)
        {
            var scenario = ScenarioV1Json.Load(FixturePath(file));
            var result = ScenarioV1Mapper.ToPlantLayout(scenario, library);

            Assert.True(result.IsValid, $"{file}: " + string.Join("; ", result.Issues.Select(i => $"{i.Code} @ {i.Path}: {i.Message}")));
            Assert.Empty(result.Issues);

            var plant = result.Plant;
            Assert.Empty(plant.Validate());
            Assert.Equal(scenario.ScenarioId, plant.Id);
            Assert.Equal(scenario.Name, plant.Name);
            Assert.Equal(scenario.Description, plant.Description);

            var zone = Assert.Single(plant.Zones);
            Assert.Equal(scenario.Zones[0].Id, zone.Id);
            Assert.Equal(scenario.Zones[0].Name, zone.Name);
            var line = Assert.Single(zone.Lines);
            Assert.Equal(scenario.Zones[0].Lines[0].Id, line.Id);
            Assert.Equal(scenario.Zones[0].Lines[0].Name, line.Name);

            var stations = plant.EnumerateStations().ToList();
            Assert.Equal(4, stations.Count);
            Assert.Equal(expectedIds, stations.Select(s => s.Id).ToArray());
            Assert.Equal(expectedIds, plant.AllIds().Where(id => id.StartsWith("st_", StringComparison.Ordinal)).ToArray());

            var sourceStations = AllStations(scenario).ToList();
            for (int i = 0; i < stations.Count; i++)
            {
                var station = stations[i];
                var source = sourceStations[i];
                Assert.Equal(source.Id, station.Id);
                Assert.Equal(source.Name, station.Name);
                Assert.Equal(source.ModelId, station.ModelId);
                Assert.NotNull(library.Find(station.ModelId)); // resolves against the starter library
                Assert.Equal(source.Transform.Pos, station.Transform.Pos);
                Assert.Equal(source.Transform.RotationY, station.Transform.RotY);
                Assert.Equal(source.Transform.EffectiveScale, station.Transform.Scale);
                Assert.Equal(source.Footprint.Size, station.Footprint.Size);
                Assert.Equal(source.Footprint.EffectiveClearance, station.Footprint.Clearance);
                Assert.Equal(source.Process.CycleTime!.Dist, station.Process!.CycleTime!.Dist);
                Assert.Equal(source.Process.CycleTime.Mean, station.Process.CycleTime.Mean);
                Assert.Equal(source.Process.CycleTime.Min, station.Process.CycleTime.Min);
                Assert.Equal(source.Process.CycleTime.Max, station.Process.CycleTime.Max);
                Assert.Equal(source.Process.CycleTime.Mode, station.Process.CycleTime.Mode);
                Assert.Equal(source.Process.CycleTime.StdDev, station.Process.CycleTime.StdDev);
                Assert.Equal(source.Process.CycleTime.Mu, station.Process.CycleTime.Mu);
                Assert.Equal(source.Process.CycleTime.Sigma, station.Process.CycleTime.Sigma);
                Assert.Equal(source.Process.Setup, station.Process.Setup);
                Assert.Equal(source.Process.Mtbf, station.Process.Mtbf);
                Assert.Equal(source.Process.Mttr, station.Process.Mttr);
                Assert.Equal(source.Process.ScrapRate, station.Process.ScrapRate);
                Assert.Equal(source.Buffer?.In?.Capacity, station.Buffer?.In?.Capacity);
                Assert.Equal(source.Buffer?.Out?.Capacity, station.Buffer?.Out?.Capacity);
                Assert.Equal(source.Tags ?? new List<string>(), station.Tags);
                Assert.Empty(station.Equipment);
            }
        }
    }

    [Fact]
    public void Map_InspectionLine_ToPlant_KeepsPositionsFootprintsAndProcess()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = ScenarioV1Json.Load(FixturePath("scenario-inspection-line.json"));
        var plant = ScenarioV1Mapper.ToPlantLayout(scenario, library).Plant;

        var vision = plant.FindStation("st_20")!;
        Assert.Equal("eq.vision.station@1.0.0", vision.ModelId);
        Assert.Equal("视觉检测", vision.Name);
        Assert.Equal(new Vector3D<float>(5600, 0, 5000), vision.Transform.Pos);
        Assert.Equal(0f, vision.Transform.RotY);
        Assert.Equal(1f, vision.Transform.Scale);
        Assert.Equal(new Vector2D<float>(1200, 1200), vision.Footprint.Size);
        Assert.Equal(800f, vision.Footprint.Clearance);
        Assert.Equal("triangular", vision.Process!.CycleTime!.Dist);
        Assert.Equal(5, vision.Process.CycleTime.Min);
        Assert.Equal(6, vision.Process.CycleTime.Mode);
        Assert.Equal(9, vision.Process.CycleTime.Max);
        Assert.Equal(36000, vision.Process.Mtbf);
        Assert.Equal(600, vision.Process.Mttr);
        Assert.Equal(new[] { "vision", "quality-gate" }, vision.Tags);
        Assert.Equal(10, vision.Buffer!.In!.Capacity);
        Assert.Equal(10, vision.Buffer.Out!.Capacity);

        var sorter = plant.FindStation("st_30")!;
        Assert.Equal("eq.sorter.delta@1.0.0", sorter.ModelId);
        Assert.Equal(new Vector3D<float>(8200, 0, 5000), sorter.Transform.Pos);
        Assert.Equal(new Vector2D<float>(1600, 1600), sorter.Footprint.Size);
        Assert.Equal(600f, sorter.Footprint.Clearance);
        Assert.Null(sorter.Buffer);
        Assert.Empty(sorter.Tags);

        var packer = plant.FindStation("st_40")!;
        Assert.Equal("normal", packer.Process!.CycleTime!.Dist);
        Assert.Equal(12, packer.Process.CycleTime.Mean);
        Assert.Equal(2, packer.Process.CycleTime.StdDev);
        Assert.Equal(8, packer.Process.CycleTime.Min);
        Assert.Equal(20, packer.Process.CycleTime.Max);
        Assert.Equal(120, packer.Process.Setup);

        var conveyor = plant.FindStation("st_10")!;
        Assert.Equal(new Vector2D<float>(3000, 900), conveyor.Footprint.Size);
        Assert.Equal(600f, conveyor.Footprint.Clearance);
        Assert.Equal("constant", conveyor.Process!.CycleTime!.Dist);
        Assert.Equal(8, conveyor.Process.CycleTime.Value);
        Assert.Equal(20, conveyor.Buffer!.Out!.Capacity);
        Assert.Null(conveyor.Buffer.In);
    }

    [Fact]
    public void Map_PalletizingAndMachining_ToPlant_KeepsRotationAndFootprints()
    {
        var library = EquipmentLibrary.LoadDefault();

        var palletizing = ScenarioV1Json.Load(FixturePath("scenario-palletizing.json"));
        var palletizingPlant = ScenarioV1Mapper.ToPlantLayout(palletizing, library).Plant;
        var robot = palletizingPlant.FindStation("st_20")!;
        Assert.Equal(90f, robot.Transform.RotY);
        Assert.Equal(new Vector3D<float>(6000, 0, 4000), robot.Transform.Pos);
        Assert.Equal(new Vector2D<float>(2600, 2600), robot.Footprint.Size);
        Assert.Equal(1200f, robot.Footprint.Clearance);
        Assert.Equal("eq.robot.palletizer@1.2.0", robot.ModelId);
        Assert.Equal(6, robot.Buffer!.In!.Capacity);
        var wrapper = palletizingPlant.FindStation("st_30")!;
        Assert.Equal(new Vector2D<float>(2000, 2000), wrapper.Footprint.Size);
        Assert.Equal(1000f, wrapper.Footprint.Clearance);
        Assert.Equal(20, wrapper.Process!.CycleTime!.Min);
        Assert.Equal(24, wrapper.Process.CycleTime.Mode);
        Assert.Equal(30, wrapper.Process.CycleTime.Max);

        var machining = ScenarioV1Json.Load(FixturePath("scenario-machining.json"));
        var machiningPlant = ScenarioV1Mapper.ToPlantLayout(machining, library).Plant;
        var lathe = machiningPlant.FindStation("st_10")!;
        Assert.Equal("lognormal", lathe.Process!.CycleTime!.Dist);
        Assert.Equal(4.1, lathe.Process.CycleTime.Mu);
        Assert.Equal(0.15, lathe.Process.CycleTime.Sigma);
        Assert.Equal(420, lathe.Process.Setup);
        Assert.Equal(28800, lathe.Process.Mtbf);
        Assert.Equal(1200, lathe.Process.Mttr);
        Assert.Equal(0.01, lathe.Process.ScrapRate);
        Assert.Equal(8, lathe.Buffer!.In!.Capacity);
        Assert.Equal(4, lathe.Buffer.Out!.Capacity);
        var vmc = machiningPlant.FindStation("st_20")!;
        Assert.Equal(new Vector3D<float>(6200, 0, 3000), vmc.Transform.Pos);
        Assert.Equal(new Vector2D<float>(2400, 2200), vmc.Footprint.Size);
        Assert.Equal(1000f, vmc.Footprint.Clearance);
        Assert.Equal(0.015, vmc.Process!.ScrapRate);
        var washer = machiningPlant.FindStation("st_30")!;
        Assert.Equal("eq.washer.ultrasonic@1.0.0", washer.ModelId);
        Assert.Equal("normal", washer.Process!.CycleTime!.Dist);
        Assert.Equal(18, washer.Process.CycleTime.Min);
        Assert.Equal(35, washer.Process.CycleTime.Max);
        var marker = machiningPlant.FindStation("st_40")!;
        Assert.Equal("eq.marker.laser@1.0.0", marker.ModelId);
        Assert.Equal("constant", marker.Process!.CycleTime!.Dist);
        Assert.Equal(5, marker.Process.CycleTime.Value);
    }

    [Fact]
    public void Map_ScenarioWithUnknownModelOrBadData_ReportsIssuesButStillBuildsPlant()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = ScenarioV1Json.Load(FixturePath("scenario-inspection-line.json"));
        scenario.Zones[0].Lines[0].Stations[1].ModelId = "eq.missing.model@9.9.9";
        scenario.Zones[0].Lines[0].Stations[2].Process.CycleTime = null;
        scenario.Zones[0].Lines[0].Stations[3].Footprint = new ScenarioFootprint { Size = new Vector2D<float>(0, 1800), Clearance = -1 };
        scenario.Products[0].Route.Add("st_999");
        scenario.Connections![0].To = "st_999";
        scenario.Orders[0].ProductId = "p_missing";

        var result = ScenarioV1Mapper.ToPlantLayout(scenario, library);
        Assert.False(result.IsValid);
        var codes = result.Issues.Select(i => i.Code).ToHashSet();
        Assert.Contains("unknown_model", codes);
        Assert.Contains("process_invalid", codes);
        Assert.Contains("footprint_invalid", codes);
        Assert.Contains("route_unknown_station", codes);
        Assert.Contains("connection_unknown_station", codes);
        Assert.Contains("order_unknown_product", codes);
        Assert.Contains(result.Issues, i => i.Code == "unknown_model" && i.Path == "zones[0].lines[0].stations[1].modelId");
        Assert.Equal(4, result.Plant.EnumerateStations().Count());
        Assert.Equal("eq.missing.model@9.9.9", result.Plant.FindStation("st_20")!.ModelId);
    }

    [Fact]
    public void Map_ScenarioWithDuplicateIdsAndWrongUnits_ReportsIssuesAndRepairsIds()
    {
        var library = EquipmentLibrary.LoadDefault();
        var scenario = ScenarioV1Json.Load(FixturePath("scenario-inspection-line.json"));
        scenario.Units = new ScenarioUnits { Length = "m", Time = "s", UpAxis = "Z" };
        scenario.Zones[0].Lines[0].Stations[2].Id = "st_10"; // duplicate
        scenario.Zones[0].Lines[0].Stations[3].Id = "9invalid";

        var result = ScenarioV1Mapper.ToPlantLayout(scenario, library);
        var codes = result.Issues.Select(i => i.Code).ToHashSet();
        Assert.Contains("unsupported_units", codes);
        Assert.Contains("duplicate_id", codes);
        Assert.Contains("id_invalid", codes);
        Assert.Equal(4, result.Plant.EnumerateStations().Count());
        Assert.Equal(4, result.Plant.EnumerateStations().Select(s => s.Id).Distinct().Count());
        Assert.Empty(result.Plant.Validate()); // repaired ids keep the resulting plant structurally valid
        Assert.True(result.Plant.ContainsId("st_10"));

        // Without a library, model ids are not resolved (no unknown_model issues).
        var noLibrary = ScenarioV1Mapper.ToPlantLayout(ScenarioV1Json.Load(FixturePath("scenario-machining.json")));
        Assert.True(noLibrary.IsValid);
        Assert.Equal(4, noLibrary.Plant.EnumerateStations().Count());
    }

    // ---------- plant → scenario mapping ----------

    [Theory]
    [InlineData("scenario-inspection-line.json")]
    [InlineData("scenario-palletizing.json")]
    [InlineData("scenario-machining.json")]
    public void Map_PlantBackToScenario_WithTemplate_MatchesOriginalExample(string fileName)
    {
        var library = EquipmentLibrary.LoadDefault();
        var original = ScenarioV1Json.Load(FixturePath(fileName));
        var imported = ScenarioV1Mapper.ToPlantLayout(original, library);

        var rebuilt = ScenarioV1Mapper.ToScenario(imported.Plant, original);
        string rebuiltJson = ScenarioV1Json.Serialize(rebuilt);
        string originalJson = ScenarioV1Json.Serialize(original);

        // Rebuilding zones/lines/stations from the plant preserves the whole scenario (including products,
        // orders, shifts, aisles, connections, simulation and metadata copied from the template).
        Assert.Equal(originalJson, rebuiltJson);

        var roundTripped = ScenarioV1Mapper.ToPlantLayout(ScenarioV1Json.Parse(rebuiltJson), library);
        Assert.True(roundTripped.IsValid);
        Assert.Equal(PlantLayoutJson.Serialize(imported.Plant), PlantLayoutJson.Serialize(roundTripped.Plant));
    }

    [Fact]
    public void Map_PlantToScenario_WithoutTemplate_SynthesizesMinimalValidScenario()
    {
        var library = EquipmentLibrary.LoadDefault();
        var original = ScenarioV1Json.Load(FixturePath("scenario-inspection-line.json"));
        var plant = ScenarioV1Mapper.ToPlantLayout(original, library).Plant;

        var synthesized = ScenarioV1Mapper.ToScenario(plant);
        Assert.Equal("1.0", synthesized.SchemaVersion);
        Assert.Equal(plant.Id, synthesized.ScenarioId);
        Assert.Equal(plant.Name, synthesized.Name);
        Assert.Equal("mm", synthesized.Units.Length);
        Assert.Equal("s", synthesized.Units.Time);
        Assert.Equal("Y", synthesized.Units.UpAxis);

        var product = Assert.Single(synthesized.Products);
        Assert.Equal("p_1", product.Id);
        Assert.Equal(new[] { "st_10", "st_20", "st_30", "st_40" }, product.Route);
        Assert.Empty(synthesized.Orders);
        Assert.Single(synthesized.Shifts);
        Assert.Equal((0.0, 28800.0), (synthesized.Shifts[0].Start, synthesized.Shifts[0].End));
        Assert.Equal(28800, synthesized.Simulation.Horizon);
        Assert.Equal(new[] { 1 }, synthesized.Simulation.Seeds);
        Assert.Equal("standard", synthesized.Simulation.Detail);
        Assert.Null(synthesized.Aisles);
        Assert.Null(synthesized.Connections);
        Assert.Null(synthesized.Metadata);

        // The synthesised scenario serializes, re-parses strictly and maps back to the same plant hierarchy.
        string json = ScenarioV1Json.Serialize(synthesized);
        var reparsed = ScenarioV1Json.Parse(json);
        var reimported = ScenarioV1Mapper.ToPlantLayout(reparsed, library);
        Assert.True(reimported.IsValid, string.Join("; ", reimported.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.Equal(PlantLayoutJson.Serialize(plant), PlantLayoutJson.Serialize(reimported.Plant));
    }

    [Fact]
    public void Map_PlantWithStationMissingProcess_UsesConstantZeroCycleTime()
    {
        var plant = PlantLayout.Create("Demo", "plant_demo");
        var zone = plant.AddZone("Zone");
        var line = plant.AddLine(zone.Id, "Line");
        var station = plant.AddStation(line.Id, "eq.conveyor.roller@1.0.0", "Roller");
        station.Transform = StationTransform.At(1000, 0, 2000, 180);
        station.Footprint = StationFootprint.Create(3000, 1000, 600);
        station.Tags.Add("transport");

        var scenario = ScenarioV1Mapper.ToScenario(plant);
        var rebuilt = Assert.Single(AllStations(scenario));
        Assert.Equal("constant", rebuilt.Process.CycleTime!.Dist);
        Assert.Equal(0, rebuilt.Process.CycleTime.Value);
        Assert.Equal(180f, rebuilt.Transform.RotationY);
        Assert.Equal(3000f, rebuilt.Footprint.Size.X);
        Assert.Equal(600f, rebuilt.Footprint.EffectiveClearance);
        Assert.Equal(new[] { "transport" }, rebuilt.Tags);
        Assert.Null(rebuilt.Transform.Scale); // default scale 1 is omitted
        Assert.Equal(180f, rebuilt.Transform.RotationY);

        string json = ScenarioV1Json.Serialize(scenario);
        var reparsed = ScenarioV1Json.Parse(json);
        Assert.Equal("p_1", Assert.Single(reparsed.Products).Id);
        Assert.Equal(new[] { station.Id }, reparsed.Products[0].Route);
    }

    // ---------- helpers ----------

    private static void AssertJsonEquivalent(string expectedJson, string actualJson)
    {
        using var expectedDoc = JsonDocument.Parse(expectedJson);
        using var actualDoc = JsonDocument.Parse(actualJson);
        AssertJsonEquivalent(expectedDoc.RootElement, actualDoc.RootElement, "$");
    }

    private static void AssertJsonEquivalent(JsonElement expected, JsonElement actual, string path)
    {
        Assert.True(expected.ValueKind == actual.ValueKind, $"{path}: kind {expected.ValueKind} != {actual.ValueKind}");
        switch (expected.ValueKind)
        {
            case JsonValueKind.Object:
                var expectedProps = expected.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                var actualProps = actual.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
                Assert.True(
                    expectedProps.Keys.OrderBy(k => k, StringComparer.Ordinal).SequenceEqual(actualProps.Keys.OrderBy(k => k, StringComparer.Ordinal)),
                    $"{path}: property sets differ. Expected [{string.Join(", ", expectedProps.Keys)}], actual [{string.Join(", ", actualProps.Keys)}]");
                foreach (var pair in expectedProps)
                    AssertJsonEquivalent(pair.Value, actualProps[pair.Key], $"{path}.{pair.Key}");
                break;
            case JsonValueKind.Array:
                Assert.Equal(expected.GetArrayLength(), actual.GetArrayLength());
                for (int i = 0; i < expected.GetArrayLength(); i++)
                    AssertJsonEquivalent(expected[i], actual[i], $"{path}[{i}]");
                break;
            case JsonValueKind.Number:
                Assert.True(expected.GetDouble() == actual.GetDouble(), $"{path}: {expected.GetDouble()} != {actual.GetDouble()}");
                break;
            case JsonValueKind.String:
                Assert.Equal(expected.GetString(), actual.GetString());
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
            case JsonValueKind.Null:
                break;
            default:
                Assert.Fail($"{path}: unexpected JSON kind {expected.ValueKind}");
                break;
        }
    }
}
