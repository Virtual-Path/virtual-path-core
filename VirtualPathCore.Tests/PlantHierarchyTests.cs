using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;
using Xunit;

namespace VirtualPathCore.Tests;

public class PlantHierarchyTests
{
    private static PlantLayout BuildSamplePlant()
    {
        var plant = PlantLayout.Create("Inspection Workshop", "plant_demo");
        var zone = plant.AddZone("Machining Hall");
        var line1 = plant.AddLine(zone.Id, "Line A");
        var line2 = plant.AddLine(zone.Id, "Line B");

        var st1 = plant.AddStation(line1.Id, "eq.cnc.vmc850@1.2.0", "VMC 850 #1");
        st1.Transform = StationTransform.At(1200, 0, 4800, 90);
        st1.Footprint = StationFootprint.Create(2400, 2200, 1000);
        st1.Process = new StationProcess
        {
            CycleTime = ProcessTimeDistribution.Triangular(55, 65, 80),
            Setup = 600,
            Mtbf = 24000,
            Mttr = 1500,
            ScrapRate = 0.015
        };
        st1.Buffer = new StationBuffer { In = new BufferCapacity { Capacity = 6 }, Out = new BufferCapacity { Capacity = 4 } };
        st1.Tags.AddRange(new[] { "machining", "cnc" });

        var scanner = plant.AddEquipment(st1.Id, "eq.sensor.post@1.0.0", "Safety Scanner");
        scanner.Transform = StationTransform.At(100, 0, -200, 45);
        scanner.Tags.Add("safety");

        var st2 = plant.AddStation(line1.Id, "eq.cnc.lathe@2.1.0", "Lathe 1");
        st2.Footprint = StationFootprint.Create(2600, 2000, 1000);
        st2.Process = new StationProcess { CycleTime = ProcessTimeDistribution.LogNormal(4.1, 0.15) };

        var st3 = plant.AddStation(line2.Id, "eq.washer.ultrasonic@1.0.0", "Washer");
        st3.Process = new StationProcess { CycleTime = ProcessTimeDistribution.Constant(25) };
        return plant;
    }

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-plant-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---------- id generation ----------

    [Fact]
    public void AddMethods_GenerateStableSequentialIds()
    {
        var plant = PlantLayout.Create("Plant");
        var z1 = plant.AddZone("Zone 1");
        var z2 = plant.AddZone("Zone 2");
        Assert.Equal("zone_1", z1.Id);
        Assert.Equal("zone_2", z2.Id);

        var l1 = plant.AddLine(z1.Id, "Line 1");
        var l2 = plant.AddLine(z1.Id, "Line 2");
        var l3 = plant.AddLine(z2.Id, "Line 3");
        Assert.Equal("line_1", l1.Id);
        Assert.Equal("line_2", l2.Id);
        Assert.Equal("line_3", l3.Id);

        var s1 = plant.AddStation(l1.Id, "eq.a@1.0.0");
        var s2 = plant.AddStation(l1.Id, "eq.b@1.0.0");
        var s3 = plant.AddStation(l2.Id, "eq.c@1.0.0");
        Assert.Equal("st_10", s1.Id);
        Assert.Equal("st_20", s2.Id);
        Assert.Equal("st_30", s3.Id);
        Assert.Equal("st_10", s1.Name); // name falls back to the generated id

        var e1 = plant.AddEquipment(s1.Id, "eq.grip@1.0.0");
        var e2 = plant.AddEquipment(s3.Id, "eq.sensor@1.0.0");
        Assert.Equal("eqp_1", e1.Id);
        Assert.Equal("eqp_2", e2.Id);

        Assert.Equal("zone_3", PlantIdGenerator.NextZoneId(plant));
        Assert.Equal("line_4", PlantIdGenerator.NextLineId(plant));
        Assert.Equal("st_40", PlantIdGenerator.NextStationId(plant));
        Assert.Equal("eqp_3", PlantIdGenerator.NextEquipmentId(plant));
        Assert.Empty(plant.Validate());
    }

    [Fact]
    public void IdGenerator_SkipsExistingIdsAndUsesStationStep()
    {
        Assert.Equal("zone_1", PlantIdGenerator.NextZoneId(Array.Empty<string>()));
        Assert.Equal("st_10", PlantIdGenerator.NextStationId(Array.Empty<string>()));
        Assert.Equal("st_30", PlantIdGenerator.NextStationId(new[] { "st_10", "st_20" }));
        Assert.Equal("st_15", PlantIdGenerator.NextStationId(new[] { "st_5" }));
        Assert.Equal("zone_4", PlantIdGenerator.NextZoneId(new[] { "zone_1", "zone_3", "zone_x", "line_9" }));
        Assert.Equal("eqp_2", PlantIdGenerator.NextEquipmentId(new[] { "eqp_1" }));
        Assert.Equal("st_25", PlantIdGenerator.NextId("st_", new[] { "st_5", "st_15" }, start: 10, step: 10));
        Assert.Equal("line_1", PlantIdGenerator.NextLineId((IEnumerable<string>?)null));
    }

    [Fact]
    public void AddMethods_AcceptExplicitIds_AndRejectDuplicatesOrInvalidIds()
    {
        var plant = PlantLayout.Create();
        var zone = plant.AddZone("Zone", "zone_main");
        Assert.Equal("zone_main", zone.Id);
        var line = plant.AddLine(zone.Id, "Line", "line_main");
        var station = plant.AddStation(line.Id, "eq.a@1.0.0", "Station", "st_10");
        var equipment = plant.AddEquipment(station.Id, "eq.b@1.0.0", "Gripper", "eqp_9");
        Assert.Equal("line_main", line.Id);
        Assert.Equal("st_10", station.Id);
        Assert.Equal("eqp_9", equipment.Id);

        // Duplicate station id inside the same line / across lines.
        var line2 = plant.AddLine(zone.Id, "Line 2");
        var duplicate = Assert.Throws<PlantValidationException>(() => plant.AddStation(line2.Id, new PlantStation { ModelId = "eq.c@1.0.0", Id = "st_10" }));
        Assert.Contains(duplicate.Issues, i => i.Code == "duplicate_id");
        Assert.Empty(line2.Stations);

        // Duplicate across node kinds (zone id already used by a station).
        var crossKind = Assert.Throws<PlantValidationException>(() => plant.AddZone("Other", "st_10"));
        Assert.Contains(crossKind.Issues, i => i.Code == "duplicate_id");
        Assert.Single(plant.Zones);

        // Invalid id syntax.
        var invalid = Assert.Throws<PlantValidationException>(() => plant.AddZone("Bad", "9bad"));
        Assert.Contains(invalid.Issues, i => i.Code == "id_invalid");
        Assert.Throws<PlantValidationException>(() => plant.AddEquipment(station.Id, new PlantEquipment { ModelId = "eq.x@1.0.0", Id = "has space" }));

        // Unknown parent ids throw and do not modify the tree.
        Assert.Throws<KeyNotFoundException>(() => plant.AddStation("line_missing", "eq.a@1.0.0"));
        Assert.Throws<KeyNotFoundException>(() => plant.AddLine("zone_missing", "L"));
        Assert.Throws<KeyNotFoundException>(() => plant.AddEquipment("st_missing", "eq.a@1.0.0"));

        // A conflicting id deep inside a subtree aborts the whole AddZone without touching the plant.
        int zonesBefore = plant.Zones.Count;
        var conflicting = new PlantZone
        {
            Id = "zone_other",
            Lines =
            {
                new PlantLine
                {
                    Id = "line_other",
                    Stations =
                    {
                        new PlantStation
                        {
                            Id = "st_other",
                            ModelId = "eq.a@1.0.0",
                            Equipment = { new PlantEquipment { Id = "eqp_9", ModelId = "eq.b@1.0.0" } }
                        }
                    }
                }
            }
        };
        Assert.Throws<PlantValidationException>(() => plant.AddZone(conflicting));
        Assert.Equal(zonesBefore, plant.Zones.Count);
    }

    [Fact]
    public void AddZone_AssignsMissingIdsThroughoutSubtree()
    {
        var plant = PlantLayout.Create();
        var subtree = new PlantZone
        {
            Lines =
            {
                new PlantLine
                {
                    Stations =
                    {
                        new PlantStation { ModelId = "eq.a@1.0.0" },
                        new PlantStation
                        {
                            ModelId = "eq.b@1.0.0",
                            Equipment = { new PlantEquipment { ModelId = "eq.c@1.0.0" } }
                        }
                    }
                }
            }
        };

        plant.AddZone(subtree);

        Assert.Equal("zone_1", subtree.Id);
        var line = Assert.Single(subtree.Lines);
        Assert.Equal("line_1", line.Id);
        Assert.Equal(new[] { "st_10", "st_20" }, line.Stations.Select(s => s.Id).ToArray());
        Assert.Equal("eqp_1", Assert.Single(line.Stations[1].Equipment).Id);
        Assert.Equal(6, plant.AllIds().Distinct().Count()); // plant + zone + line + 2 stations + equipment
    }

    // ---------- lookup ----------

    [Fact]
    public void FindAndEnumerate_ReturnsNodesAndLocations()
    {
        var plant = BuildSamplePlant();

        Assert.Same(plant.Zones[0], plant.FindZone("zone_1"));
        Assert.Equal("Line B", plant.FindLine("line_2")!.Name);
        Assert.Equal("Lathe 1", plant.FindStation("st_20")!.Name);
        Assert.Equal("Safety Scanner", plant.FindEquipment("eqp_1")!.Name);
        Assert.Null(plant.FindZone("nope"));
        Assert.Null(plant.FindLine("nope"));
        Assert.Null(plant.FindStation("nope"));
        Assert.Null(plant.FindEquipment("nope"));
        Assert.Null(plant.FindZone(null));

        Assert.Equal(new[] { "line_1", "line_2" }, plant.EnumerateLines().Select(l => l.Id).ToArray());
        Assert.Equal(new[] { "st_10", "st_20", "st_30" }, plant.EnumerateStations().Select(s => s.Id).ToArray());
        Assert.Equal(new[] { "eqp_1" }, plant.EnumerateEquipment().Select(e => e.Id).ToArray());

        var location = plant.LocateStation("st_20");
        Assert.NotNull(location);
        Assert.Equal("zone_1", location!.Zone.Id);
        Assert.Equal("line_1", location.Line.Id);
        Assert.Equal("st_20", location.Station.Id);
        Assert.Equal(0, location.ZoneIndex);
        Assert.Equal(0, location.LineIndex);
        Assert.Equal(1, location.StationIndex);
        Assert.Null(plant.LocateStation("st_10x"));

        Assert.True(plant.ContainsId("zone_1"));
        Assert.True(plant.ContainsId("line_2"));
        Assert.True(plant.ContainsId("st_30"));
        Assert.True(plant.ContainsId("eqp_1"));
        Assert.False(plant.ContainsId("missing"));
        Assert.False(plant.ContainsId(""));

        var allIds = plant.AllIds().ToList();
        Assert.Contains("plant_demo", allIds);
        Assert.Contains("zone_1", allIds);
        Assert.Contains("eqp_1", allIds);
        Assert.Equal(allIds.Count, allIds.Distinct().Count());
    }

    // ---------- remove ----------

    [Fact]
    public void RemoveMethods_CascadeToDescendants_AndReturnFalseWhenMissing()
    {
        var plant = BuildSamplePlant();

        Assert.True(plant.RemoveEquipment("eqp_1"));
        Assert.Null(plant.FindEquipment("eqp_1"));
        Assert.NotNull(plant.FindStation("st_10"));
        Assert.False(plant.RemoveEquipment("eqp_1"));

        Assert.True(plant.RemoveStation("st_10"));
        Assert.Null(plant.FindStation("st_10"));
        Assert.NotNull(plant.FindLine("line_1"));
        Assert.Equal(new[] { "st_20", "st_30" }, plant.EnumerateStations().Select(s => s.Id).ToArray());

        Assert.True(plant.RemoveLine("line_1"));
        Assert.Null(plant.FindLine("line_1"));
        Assert.Null(plant.FindStation("st_20"));
        Assert.False(plant.RemoveLine("line_1"));
        Assert.Equal(new[] { "st_30" }, plant.EnumerateStations().Select(s => s.Id).ToArray());

        Assert.True(plant.RemoveZone("zone_1"));
        Assert.Empty(plant.Zones);
        Assert.Empty(plant.EnumerateStations());
        Assert.False(plant.RemoveZone("zone_1"));
        Assert.False(plant.RemoveStation("st_30"));
    }

    // ---------- move ----------

    [Fact]
    public void MoveMethods_ReorderAndReparent()
    {
        var plant = PlantLayout.Create();
        var z1 = plant.AddZone("Z1");
        var z2 = plant.AddZone("Z2");
        var z3 = plant.AddZone("Z3");
        var l1 = plant.AddLine(z1.Id, "L1");
        var l2 = plant.AddLine(z1.Id, "L2");
        var l3 = plant.AddLine(z1.Id, "L3");
        var s10 = plant.AddStation(l1.Id, "eq.a@1.0.0");
        var s20 = plant.AddStation(l1.Id, "eq.b@1.0.0");
        var s30 = plant.AddStation(l1.Id, "eq.c@1.0.0");
        var s40 = plant.AddStation(l2.Id, "eq.d@1.0.0");
        var s50 = plant.AddStation(l2.Id, "eq.e@1.0.0");
        var e1 = plant.AddEquipment(s10.Id, "eq.g@1.0.0");
        var e2 = plant.AddEquipment(s10.Id, "eq.h@1.0.0");
        var e3 = plant.AddEquipment(s20.Id, "eq.i@1.0.0");

        // Zones: reorder, clamp, unknown.
        Assert.True(plant.MoveZone(z3.Id, 0));
        Assert.Equal(new[] { "zone_3", "zone_1", "zone_2" }, plant.Zones.Select(z => z.Id).ToArray());
        Assert.True(plant.MoveZone(z3.Id, 99));
        Assert.Equal(new[] { "zone_1", "zone_2", "zone_3" }, plant.Zones.Select(z => z.Id).ToArray());
        Assert.False(plant.MoveZone("zone_missing", 0));

        // Lines: reorder within a zone and reparent to another zone.
        Assert.True(plant.MoveLine(l3.Id, z1.Id, 0));
        Assert.Equal(new[] { "line_3", "line_1", "line_2" }, z1.Lines.Select(l => l.Id).ToArray());
        Assert.True(plant.MoveLine(l1.Id, z1.Id, 1));
        Assert.Equal(new[] { "line_3", "line_1", "line_2" }, z1.Lines.Select(l => l.Id).ToArray());
        Assert.True(plant.MoveLine(l3.Id, z2.Id, 5));
        Assert.Equal(new[] { "line_1", "line_2" }, z1.Lines.Select(l => l.Id).ToArray());
        Assert.Equal(new[] { "line_3" }, z2.Lines.Select(l => l.Id).ToArray());
        Assert.False(plant.MoveLine("line_missing", z1.Id, 0));
        Assert.False(plant.MoveLine(l1.Id, "zone_missing", 0));
        Assert.Contains(z1.Lines, l => l.Id == "line_1");

        // Stations: reorder within a line, reparent, clamp, unknown target leaves the tree untouched.
        Assert.True(plant.MoveStation(s30.Id, l1.Id, 0));
        Assert.Equal(new[] { "st_30", "st_10", "st_20" }, l1.Stations.Select(s => s.Id).ToArray());
        Assert.True(plant.MoveStation(s10.Id, l2.Id, 99));
        Assert.Equal(new[] { "st_40", "st_50", "st_10" }, l2.Stations.Select(s => s.Id).ToArray());
        Assert.True(plant.MoveStation(s20.Id, l2.Id, 1));
        Assert.Equal(new[] { "st_40", "st_20", "st_50", "st_10" }, l2.Stations.Select(s => s.Id).ToArray());
        Assert.Equal(new[] { "st_30" }, l1.Stations.Select(s => s.Id).ToArray());
        Assert.False(plant.MoveStation(s30.Id, "line_missing", 0));
        Assert.Equal(new[] { "st_30" }, l1.Stations.Select(s => s.Id).ToArray());

        // Equipment: reparent between stations.
        Assert.True(plant.MoveEquipment(e1.Id, s20.Id, 0));
        Assert.Equal(new[] { e1.Id, e3.Id }, plant.FindStation(s20.Id)!.Equipment.Select(e => e.Id).ToArray());
        Assert.True(plant.MoveEquipment(e2.Id, s20.Id, 99));
        Assert.Equal(new[] { e1.Id, e3.Id, e2.Id }, plant.FindStation(s20.Id)!.Equipment.Select(e => e.Id).ToArray());
        Assert.False(plant.MoveEquipment(e1.Id, "st_missing", 0));
        Assert.Contains(plant.FindStation(s20.Id)!.Equipment, e => e.Id == e1.Id);
        Assert.Empty(plant.Validate());
    }

    // ---------- validation ----------

    [Fact]
    public void Validator_AcceptsSamplePlant_AndListsIssueCodesForBrokenPlant()
    {
        var valid = BuildSamplePlant();
        Assert.Empty(valid.Validate());
        valid.EnsureValid();

        var plant = BuildSamplePlant();
        plant.Zones[0].Lines[0].Stations[1].Id = "st_10"; // duplicate
        plant.Zones[0].Lines[0].Stations[0].ModelId = "bad model id";
        plant.Zones[0].Lines[0].Stations[0].Transform.Scale = 0f;
        plant.Zones[0].Lines[0].Stations[0].Footprint = StationFootprint.Create(0, 1000, -5);
        plant.Zones[0].Lines[0].Stations[0].Process = new StationProcess
        {
            CycleTime = ProcessTimeDistribution.Triangular(10, 20, 15),
            Setup = -1,
            ScrapRate = 1.5
        };
        plant.Zones[0].Lines[1].Stations[0].Process = new StationProcess(); // missing cycleTime
        plant.Zones[0].Lines[1].Stations[0].Buffer = new StationBuffer { In = new BufferCapacity { Capacity = -1 } };
        plant.Zones[0].Lines[1].Stations[0].Tags.AddRange(new[] { "x", "x", "" });

        var issues = plant.Validate();
        var codes = issues.Select(i => i.Code).ToHashSet();
        Assert.Contains("duplicate_id", codes);
        Assert.Contains("model_id_invalid", codes);
        Assert.Contains("scale_invalid", codes);
        Assert.Contains("footprint_width_invalid", codes);
        Assert.Contains("clearance_invalid", codes);
        Assert.Contains("process_invalid", codes);
        Assert.Contains("buffer_capacity_invalid", codes);
        Assert.Contains("tag_invalid", codes);
        Assert.Contains("tag_duplicate", codes);
        Assert.Equal(issues.Count, issues.Select(i => (i.Code, i.Path, i.Message)).Distinct().Count());

        var ex = Assert.Throws<PlantValidationException>(() => plant.EnsureValid());
        Assert.Equal(issues.Count, ex.Issues.Count);
        Assert.Contains("Plant validation failed", ex.Message);
    }

    [Fact]
    public void Validator_FlagsPlantLevelProblems_AndEquipmentProblems()
    {
        var plant = new PlantLayout { SchemaVersion = "2.0", Id = "", Name = "" };
        var codes = plant.Validate().Select(i => i.Code).ToHashSet();
        Assert.Contains("unsupported_schema_version", codes);
        Assert.Contains("id_required", codes);
        Assert.Contains("name_required", codes);

        Assert.Contains(PlantLayoutValidator.Validate(null), i => i.Code == "plant_required");

        var plant2 = PlantLayout.Create();
        var zone = plant2.AddZone("Z");
        var line = plant2.AddLine(zone.Id, "L");
        var station = plant2.AddStation(line.Id, "eq.a@1.0.0");
        station.Name = "";
        station.Process = new StationProcess { CycleTime = ProcessTimeDistribution.Constant(10), Mtbf = 0, Mttr = -1 };
        station.Equipment.Add(new PlantEquipment { Id = "eqp_1", ModelId = "", Transform = new StationTransform { Scale = -1 } });
        station.Tags.Add(new string('t', 65));

        var issues = plant2.Validate();
        Assert.Contains(issues, i => i.Code == "process_invalid" && i.Path.EndsWith(".process"));
        Assert.Contains(issues, i => i.Code == "model_id_required" && i.Path.Contains(".equipment[0]"));
        Assert.Contains(issues, i => i.Code == "scale_invalid" && i.Path.Contains(".equipment[0]"));
        Assert.Contains(issues, i => i.Code == "tag_invalid");
        // Station with empty name is tolerated (only ids / geometry / references are enforced).
        Assert.DoesNotContain(issues, i => i.Code == "name_required");
    }

    [Fact]
    public void ProcessTimeDistribution_ValidatesEverySchemaVariant()
    {
        var valid = new[]
        {
            ProcessTimeDistribution.Constant(0),
            ProcessTimeDistribution.Constant(8.5),
            ProcessTimeDistribution.Uniform(1, 2),
            ProcessTimeDistribution.Triangular(5, 6, 9),
            ProcessTimeDistribution.Normal(12, 2, 8, 20),
            ProcessTimeDistribution.Normal(25, 3),
            ProcessTimeDistribution.LogNormal(4.1, 0.15),
            ProcessTimeDistribution.Exponential(3.5),
            ProcessTimeDistribution.Empirical(1, 2.5, 3)
        };
        foreach (var dist in valid)
            Assert.Null(dist.Validate());

        var invalid = new[]
        {
            new ProcessTimeDistribution { Dist = "constant" }, // missing value
            ProcessTimeDistribution.Constant(-1),
            new ProcessTimeDistribution { Dist = "constant", Value = 1, Mean = 2 }, // extra field
            new ProcessTimeDistribution { Dist = "Triangular", Min = 1, Mode = 2, Max = 3 }, // wrong casing
            new ProcessTimeDistribution { Dist = "beta", Value = 1 }, // unknown
            ProcessTimeDistribution.Uniform(3, 2),
            new ProcessTimeDistribution { Dist = "uniform", Min = 1 },
            ProcessTimeDistribution.Triangular(1, 3, 2),
            ProcessTimeDistribution.Triangular(2, 1, 3),
            new ProcessTimeDistribution { Dist = "normal", Mean = 10, StdDev = 0 },
            new ProcessTimeDistribution { Dist = "normal", Mean = 10, StdDev = 2, Min = 5, Max = 3 },
            new ProcessTimeDistribution { Dist = "normal", Mean = -1, StdDev = 2 },
            ProcessTimeDistribution.LogNormal(4.1, 0),
            new ProcessTimeDistribution { Dist = "lognormal", Mu = 1 },
            ProcessTimeDistribution.Exponential(0),
            ProcessTimeDistribution.Empirical(),
            ProcessTimeDistribution.Empirical(1, -2),
            new ProcessTimeDistribution { Dist = "empirical", Samples = new List<double> { 1 }, Value = 2 }
        };
        foreach (var dist in invalid)
            Assert.NotNull(dist.Validate());

        Assert.Contains("min must be <= mode <= max", ProcessTimeDistribution.Triangular(1, 3, 2).Validate());
        Assert.Contains("samples", ProcessTimeDistribution.Empirical().Validate());
    }

    // ---------- clone ----------

    [Fact]
    public void Clone_IsDeepCopy()
    {
        var original = BuildSamplePlant();
        var clone = original.Clone();
        Assert.Empty(clone.Validate());

        clone.Name = "Changed";
        clone.Zones[0].Lines[0].Stations[0].Transform.Pos = new Vector3D<float>(1, 2, 3);
        clone.Zones[0].Lines[0].Stations[0].Footprint.Width = 111;
        clone.Zones[0].Lines[0].Stations[0].Tags.Add("extra");
        clone.Zones[0].Lines[0].Stations[0].Process!.CycleTime!.Mode = 999;
        clone.Zones[0].Lines[0].Stations[0].Buffer!.In!.Capacity = 99;
        clone.Zones[0].Lines[0].Stations[0].Equipment[0].Name = "Renamed";
        clone.Zones[0].Lines[0].Stations.Clear();
        clone.Zones.RemoveAt(0);

        Assert.Equal("Inspection Workshop", original.Name);
        var station = original.FindStation("st_10")!;
        Assert.Equal(new Vector3D<float>(1200, 0, 4800), station.Transform.Pos);
        Assert.Equal(2400f, station.Footprint.Width);
        Assert.Equal(new[] { "machining", "cnc" }, station.Tags);
        Assert.Equal(65, station.Process!.CycleTime!.Mode);
        Assert.Equal(6, station.Buffer!.In!.Capacity);
        Assert.Equal("Safety Scanner", station.Equipment[0].Name);
        Assert.Equal(3, original.EnumerateStations().Count());
        Assert.Single(original.Zones);
    }

    // ---------- JSON ----------

    [Fact]
    public void PlantLayoutJson_RoundTripsHierarchy_WithCamelCaseAndCompactArrays()
    {
        var plant = BuildSamplePlant();
        string json = PlantLayoutJson.Serialize(plant);

        using (var doc = JsonDocument.Parse(json))
        {
            var root = doc.RootElement;
            Assert.Equal("1.0", root.GetProperty("schemaVersion").GetString());
            Assert.Equal("plant_demo", root.GetProperty("id").GetString());
            Assert.Equal("Inspection Workshop", root.GetProperty("name").GetString());

            var station = root.GetProperty("zones")[0].GetProperty("lines")[0].GetProperty("stations")[0];
            Assert.Equal("st_10", station.GetProperty("id").GetString());
            Assert.Equal("VMC 850 #1", station.GetProperty("name").GetString());
            Assert.Equal("eq.cnc.vmc850@1.2.0", station.GetProperty("modelId").GetString());

            var transform = station.GetProperty("transform");
            var pos = transform.GetProperty("pos");
            Assert.Equal(JsonValueKind.Array, pos.ValueKind);
            Assert.Equal(new[] { 1200f, 0f, 4800f }, new[] { pos[0].GetSingle(), pos[1].GetSingle(), pos[2].GetSingle() });
            Assert.Equal(90f, transform.GetProperty("rotY").GetSingle());
            Assert.Equal(1f, transform.GetProperty("scale").GetSingle());
            Assert.False(transform.TryGetProperty("X", out _));

            var footprint = station.GetProperty("footprint");
            var size = footprint.GetProperty("size");
            Assert.Equal(new[] { 2400f, 2200f }, new[] { size[0].GetSingle(), size[1].GetSingle() });
            Assert.Equal(1000f, footprint.GetProperty("clearance").GetSingle());

            var process = station.GetProperty("process");
            var cycle = process.GetProperty("cycleTime");
            Assert.Equal("triangular", cycle.GetProperty("dist").GetString());
            Assert.Equal(55, cycle.GetProperty("min").GetDouble());
            Assert.Equal(65, cycle.GetProperty("mode").GetDouble());
            Assert.Equal(80, cycle.GetProperty("max").GetDouble());
            Assert.False(cycle.TryGetProperty("mean", out _));
            Assert.False(cycle.TryGetProperty("samples", out _));
            Assert.Equal(0.015, process.GetProperty("scrapRate").GetDouble());

            Assert.Equal(6, station.GetProperty("buffer").GetProperty("in").GetProperty("capacity").GetInt32());
            Assert.Equal(4, station.GetProperty("buffer").GetProperty("out").GetProperty("capacity").GetInt32());
            Assert.Equal(new[] { "machining", "cnc" }, station.GetProperty("tags").EnumerateArray().Select(t => t.GetString()).ToArray());

            var equipment = station.GetProperty("equipment")[0];
            Assert.Equal("eqp_1", equipment.GetProperty("id").GetString());
            Assert.Equal("eq.sensor.post@1.0.0", equipment.GetProperty("modelId").GetString());
            Assert.Equal(45f, equipment.GetProperty("transform").GetProperty("rotY").GetSingle());

            // Stations without a process omit the optional blocks entirely.
            var second = root.GetProperty("zones")[0].GetProperty("lines")[0].GetProperty("stations")[1];
            Assert.False(second.TryGetProperty("buffer", out _));
            Assert.Equal("lognormal", second.GetProperty("process").GetProperty("cycleTime").GetProperty("dist").GetString());
            Assert.False(second.GetProperty("process").TryGetProperty("setup", out _));
        }

        var restored = PlantLayoutJson.Deserialize(json);
        Assert.Empty(restored.Validate());
        Assert.Equal(json, PlantLayoutJson.Serialize(restored)); // stable round-trip

        var st = restored.FindStation("st_10")!;
        Assert.Equal("VMC 850 #1", st.Name);
        Assert.Equal(new Vector3D<float>(1200, 0, 4800), st.Transform.Pos);
        Assert.Equal(90f, st.Transform.RotY);
        Assert.Equal(1f, st.Transform.Scale);
        Assert.Equal(new Vector2D<float>(2400, 2200), st.Footprint.Size);
        Assert.Equal(1000f, st.Footprint.Clearance);
        Assert.Equal(6, st.Buffer!.In!.Capacity);
        Assert.Equal(4, st.Buffer.Out!.Capacity);
        Assert.Equal("triangular", st.Process!.CycleTime!.Dist);
        Assert.Equal(65, st.Process.CycleTime.Mode);
        Assert.Equal(600, st.Process.Setup);
        Assert.Equal(24000, st.Process.Mtbf);
        Assert.Equal(1500, st.Process.Mttr);
        Assert.Equal(0.015, st.Process.ScrapRate);
        Assert.Equal(new[] { "machining", "cnc" }, st.Tags);

        var eq = restored.FindEquipment("eqp_1")!;
        Assert.Equal("Safety Scanner", eq.Name);
        Assert.Equal(new Vector3D<float>(100, 0, -200), eq.Transform.Pos);
        Assert.Equal(45f, eq.Transform.RotY);

        var lathe = restored.FindStation("st_20")!;
        Assert.Null(lathe.Process!.Setup);
        Assert.Equal("lognormal", lathe.Process.CycleTime!.Dist);
        Assert.Equal(4.1, lathe.Process.CycleTime.Mu);
        Assert.Equal(0.15, lathe.Process.CycleTime.Sigma);
        Assert.NotNull(restored.FindLine("line_2"));
        Assert.Equal(3, restored.EnumerateStations().Count());
    }

    [Fact]
    public void PlantLayoutJson_SaveAndLoad_FileRoundTrip()
    {
        string dir = CreateTempDirectory();
        try
        {
            string path = Path.Combine(dir, "nested", "plant-layout.json");
            var plant = BuildSamplePlant();
            PlantLayoutJson.Save(path, plant);

            Assert.True(File.Exists(path));
            var loaded = PlantLayoutJson.Load(path);
            Assert.Empty(loaded.Validate());
            Assert.Equal(PlantLayoutJson.Serialize(plant), PlantLayoutJson.Serialize(loaded));
            Assert.Equal("eq.cnc.vmc850@1.2.0", loaded.FindStation("st_10")!.ModelId);
            Assert.Throws<FileNotFoundException>(() => PlantLayoutJson.Load(Path.Combine(dir, "missing.json")));
            Assert.Throws<InvalidDataException>(() => PlantLayoutJson.Deserialize("  "));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void ProjectService_EmbedsPlantLayout_WithoutBreakingExistingProjects()
    {
        string dir = CreateTempDirectory();
        try
        {
            var plant = BuildSamplePlant();
            string withPlantPath = Path.Combine(dir, "with-plant.vpproj");
            string plainPath = Path.Combine(dir, "plain.vpproj");

            ProjectService.Save(withPlantPath, Array.Empty<SceneObjectViewModel>(), plantLayout: plant);
            string projectJson = File.ReadAllText(withPlantPath);
            Assert.Contains("\"PlantLayout\"", projectJson);
            Assert.Contains("\"ModelId\": \"eq.cnc.vmc850@1.2.0\"", projectJson);

            var loaded = ProjectService.LoadPlantLayout(withPlantPath);
            Assert.NotNull(loaded);
            Assert.Empty(loaded!.Validate());
            Assert.Equal("Inspection Workshop", loaded.Name);
            Assert.Equal(new[] { "st_10", "st_20", "st_30" }, loaded.EnumerateStations().Select(s => s.Id).ToArray());
            var st = loaded.FindStation("st_10")!;
            Assert.Equal(new Vector3D<float>(1200, 0, 4800), st.Transform.Pos);
            Assert.Equal(90f, st.Transform.RotY);
            Assert.Equal(new Vector2D<float>(2400, 2200), st.Footprint.Size);
            Assert.Equal("triangular", st.Process!.CycleTime!.Dist);
            Assert.Equal("eqp_1", Assert.Single(st.Equipment).Id);
            Assert.Equal("eq.cnc.vmc850@1.2.0", loaded.FindStation("st_10")!.ModelId);

            // Existing load path keeps working when a project carries a plant layout.
            Assert.Empty(ProjectService.Load(withPlantPath));

            // Projects saved without a plant layout keep the previous file shape and load as null.
            ProjectService.Save(plainPath, Array.Empty<SceneObjectViewModel>());
            Assert.DoesNotContain("PlantLayout", File.ReadAllText(plainPath));
            Assert.Null(ProjectService.LoadPlantLayout(plainPath));
            Assert.Null(ProjectService.LoadPlantLayout(Path.Combine(dir, "missing.vpproj")));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
