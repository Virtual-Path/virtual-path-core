using System;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// M8 geometry service tests: rotated OBB / AABB math, SAT overlap, sim-parity clearance semantics
/// (<c>gap &gt;= max(clearanceA, clearanceB)</c>), aisle checks, bbox queries, JSON export round-trip,
/// Scenario v1 export faithfulness and the MainViewModel export entry point.
/// </summary>
public class PlantGeometryServiceTests
{
    private static PlantStation Station(string id, float x, float z, float width = 1000, float depth = 1000,
        float rot = 0, float clearance = 0, float y = 0, string modelId = "eq.test@1.0.0") => new()
    {
        Id = id,
        Name = id,
        ModelId = modelId,
        Transform = StationTransform.At(x, y, z, rot),
        Footprint = StationFootprint.Create(width, depth, clearance)
    };

    private static PlantLayout PlantWith(params PlantStation[] stations)
    {
        var line = new PlantLine { Id = "line_1", Name = "Line 1" };
        line.Stations.AddRange(stations);
        var zone = new PlantZone { Id = "zone_1", Name = "Zone 1" };
        zone.Lines.Add(line);
        PlantLayout plant = PlantLayout.Create("Test Plant", "plant_test");
        plant.Zones.Add(zone);
        return plant;
    }

    private static OrientedFootprint Obb(PlantStation station) => PlantGeometryService.FootprintOf(station);

    // ---------- OBB math ----------

    [Fact]
    public void Overlaps_AndDistance_AxisAligned_OverlapTouchGap()
    {
        OrientedFootprint a = Obb(Station("a", 0, 0));
        OrientedFootprint overlapping = Obb(Station("b", 500, 0));
        OrientedFootprint touching = Obb(Station("t", 1000, 0));
        OrientedFootprint apart = Obb(Station("g", 1500, 0));

        Assert.True(PlantGeometryService.Overlaps(a, overlapping));
        Assert.True(PlantGeometryService.Overlaps(overlapping, a));
        Assert.Equal(0.0, PlantGeometryService.Distance(a, overlapping));
        Assert.Equal(0.0, PlantGeometryService.Distance(overlapping, a));

        // Touching along an edge is not an overlap and has zero gap.
        Assert.False(PlantGeometryService.Overlaps(a, touching));
        Assert.False(PlantGeometryService.Overlaps(touching, a));
        Assert.Equal(0.0, PlantGeometryService.Distance(a, touching), 6);

        Assert.False(PlantGeometryService.Overlaps(a, apart));
        Assert.False(PlantGeometryService.Overlaps(apart, a));
        Assert.Equal(500.0, PlantGeometryService.Distance(a, apart), 6);
        Assert.Equal(500.0, PlantGeometryService.Distance(apart, a), 6);

        // Diagonal separation uses the shortest vertex-to-edge distance.
        OrientedFootprint diagonal = Obb(Station("d", 1300, 400));
        Assert.False(PlantGeometryService.Overlaps(a, diagonal));
        Assert.Equal(300.0, PlantGeometryService.Distance(a, diagonal), 6);
    }

    [Fact]
    public void RotatedFootprint_HasExpectedCornersAndAabb()
    {
        // 2000 (X) × 400 (Z) rotated 90°: occupies 400 along X and 2000 along Z.
        OrientedFootprint quarter = Obb(Station("q", 0, 0, 2000, 400, rot: 90));
        Assert.Equal(0.0, quarter.AxisX.X, 9);
        Assert.Equal(1.0, quarter.AxisX.Z, 9);
        Assert.Equal(-1.0, quarter.AxisZ.X, 9);
        Assert.Equal(0.0, quarter.AxisZ.Z, 9);

        GeometryPoint2[] corners = quarter.Corners();
        Assert.Equal(4, corners.Length);
        Assert.Equal(-200.0, corners[0].X, 6);
        Assert.Equal(1000.0, corners[0].Z, 6);
        Assert.Equal(-200.0, corners[1].X, 6);
        Assert.Equal(-1000.0, corners[1].Z, 6);
        Assert.Equal(200.0, corners[2].X, 6);
        Assert.Equal(-1000.0, corners[2].Z, 6);
        Assert.Equal(200.0, corners[3].X, 6);
        Assert.Equal(1000.0, corners[3].Z, 6);

        var (minX, minZ, maxX, maxZ) = quarter.Aabb();
        Assert.Equal(-200.0, minX, 6);
        Assert.Equal(-1000.0, minZ, 6);
        Assert.Equal(200.0, maxX, 6);
        Assert.Equal(1000.0, maxZ, 6);

        // 1000 × 1000 at 45° is a diamond with half-extent 500 * sqrt(2).
        OrientedFootprint diamond = Obb(Station("diamond", 0, 0, 1000, 1000, rot: 45));
        var box = diamond.Aabb();
        double half = 500.0 * Math.Sqrt(2.0);
        Assert.Equal(-half, box.MinX, 6);
        Assert.Equal(-half, box.MinZ, 6);
        Assert.Equal(half, box.MaxX, 6);
        Assert.Equal(half, box.MaxZ, 6);
    }

    [Fact]
    public void RotatedFootprint_OverlapAndDistance_RespectRotation()
    {
        // Long rotated footprint: 400 wide along X, 2000 deep along Z.
        OrientedFootprint rotated = Obb(Station("a", 0, 0, 2000, 400, rot: 90));
        OrientedFootprint Small(float x) => Obb(Station("b", x, 0, 400, 400));

        Assert.True(PlantGeometryService.Overlaps(rotated, Small(0)));
        Assert.True(PlantGeometryService.Overlaps(rotated, Small(150)));
        // Right edge of the rotated box is X = 200; the 400×400 box starts at x - 200.
        Assert.False(PlantGeometryService.Overlaps(rotated, Small(400)));
        Assert.Equal(0.0, PlantGeometryService.Distance(rotated, Small(400)), 6);
        Assert.False(PlantGeometryService.Overlaps(rotated, Small(500)));
        Assert.Equal(100.0, PlantGeometryService.Distance(rotated, Small(500)), 6);
        Assert.Equal(100.0, PlantGeometryService.Distance(Small(500), rotated), 6);

        // Same box placed above the rotated footprint (Z edge at 1000 → box starts at z = 1000 when centred at 1200).
        Assert.True(PlantGeometryService.Overlaps(rotated, Obb(Station("c", 0, 900, 400, 400))));
        Assert.False(PlantGeometryService.Overlaps(rotated, Obb(Station("c", 0, 1200, 400, 400))));
        Assert.Equal(0.0, PlantGeometryService.Distance(rotated, Obb(Station("c", 0, 1200, 400, 400))), 6);
        Assert.Equal(50.0, PlantGeometryService.Distance(rotated, Obb(Station("c", 0, 1250, 400, 400))), 6);

        // Diamond (1000×1000 at 45°): top vertex at z = 707.1068; a 200×200 box centred at (0, 850) starts at z = 750.
        OrientedFootprint diamond = Obb(Station("d", 0, 0, 1000, 1000, rot: 45));
        OrientedFootprint above = Obb(Station("e", 0, 850, 200, 200));
        Assert.False(PlantGeometryService.Overlaps(diamond, above));
        double expectedGap = 750.0 - 500.0 * Math.Sqrt(2.0);
        Assert.Equal(expectedGap, PlantGeometryService.Distance(diamond, above), 6);
        Assert.Equal(expectedGap, PlantGeometryService.Distance(above, diamond), 6);
        Assert.True(PlantGeometryService.Overlaps(diamond, Obb(Station("f", 0, 650, 200, 200))));
    }

    [Fact]
    public void FootprintOf_RejectsNonPositiveOrNonFiniteDimensions()
    {
        Assert.Throws<ArgumentException>(() => Obb(Station("x", 0, 0, width: 0)));
        Assert.Throws<ArgumentException>(() => Obb(Station("x", 0, 0, depth: -10)));
        Assert.Throws<ArgumentException>(() => Obb(Station("x", float.NaN, 0)));
        Assert.Throws<ArgumentException>(() => Obb(Station("x", 0, 0, rot: float.PositiveInfinity)));
        Assert.Throws<ArgumentNullException>(() => PlantGeometryService.FootprintOf(null!));
    }

    // ---------- overlap / clearance rules ----------

    [Fact]
    public void EvaluatePair_AndCheckLayout_ClearanceUsesMaxOfBothStations()
    {
        PlantStation a = Station("st_a", 0, 0, clearance: 1000);
        PlantStation b = Station("st_b", 1500, 0, clearance: 600);

        PlantGeometryPairResult pair = PlantGeometryService.EvaluatePair(a, b);
        Assert.False(pair.Overlaps);
        Assert.Equal("st_a", pair.StationA);
        Assert.Equal("st_b", pair.StationB);
        Assert.Equal(500.0, pair.EdgeGapMm, 6);
        Assert.Equal(1000.0, pair.RequiredClearanceMm, 6);
        Assert.False(pair.ClearanceSatisfied);

        PlantLayout plant = PlantWith(a, b);
        var violations = PlantGeometryService.CheckLayout(plant);
        var violation = Assert.Single(violations);
        Assert.Equal("LAYOUT_CLEARANCE_VIOLATION", violation.Code);
        Assert.Equal("error", violation.Severity);
        Assert.Equal(new[] { "st_a", "st_b" }, violation.EntityIds.ToArray());
        Assert.Equal(500.0, violation.GapMm!.Value, 6);
        Assert.Equal(1000.0, violation.RequiredMm!.Value, 6);
        Assert.Equal("Stations st_a and st_b are 500 mm apart, below the required clearance of 1000 mm.", violation.Message);
        Assert.Equal("Increase the spacing between st_a and st_b to at least 1000 mm.", violation.FixHint);
        Assert.Equal(violations.Select(v => v.Code), PlantGeometryService.QueryOverlaps(plant).Select(v => v.Code));
        Assert.Single(PlantGeometryService.QueryOverlaps(plant));

        // Gap exactly equal to max clearance is accepted (sim tolerance semantics).
        Assert.True(PlantGeometryService.EvaluatePair(a, Station("st_b", 2000, 0, clearance: 600)).ClearanceSatisfied);
        Assert.Empty(PlantGeometryService.CheckLayout(PlantWith(a, Station("st_b", 2000, 0, clearance: 600))));
        Assert.Empty(PlantGeometryService.CheckLayout(PlantWith(a, Station("st_b", 2000.0001f, 0, clearance: 600))));

        // Just below the requirement violates.
        var justBelow = Assert.Single(PlantGeometryService.CheckLayout(PlantWith(a, Station("st_b", 1999.9f, 0, clearance: 600))));
        Assert.Equal("LAYOUT_CLEARANCE_VIOLATION", justBelow.Code);
        Assert.Equal(999.9, justBelow.GapMm!.Value, 2);

        // max(clearanceA, clearanceB) — not the sum: 600 + 1000 = 1600 would fail, 1200 passes because max is 1000.
        PlantStation small = Station("st_small", 0, 0, clearance: 600);
        PlantStation big = Station("st_big", 2200, 0, clearance: 1000);
        Assert.Empty(PlantGeometryService.CheckLayout(PlantWith(small, big)));

        // The smaller clearance value never lowers the requirement, regardless of order.
        var reversed = Assert.Single(PlantGeometryService.CheckLayout(PlantWith(Station("st_b", 1500, 0, clearance: 600), Station("st_a", 0, 0, clearance: 1000))));
        Assert.Equal(1000.0, reversed.RequiredMm!.Value, 6);
        Assert.Equal(new[] { "st_a", "st_b" }, reversed.EntityIds.ToArray());
    }

    [Fact]
    public void CheckLayout_OverlapTakesPrecedence_AndUsesSortedEntityIds()
    {
        // Declaration order st_b then st_a; entity ids are sorted ordinally in the violation.
        PlantLayout plant = PlantWith(
            Station("st_b", 0, 0, clearance: 1000),
            Station("st_a", 200, 0, clearance: 1000));

        var violation = Assert.Single(PlantGeometryService.CheckLayout(plant));
        Assert.Equal("LAYOUT_FOOTPRINT_OVERLAP", violation.Code);
        Assert.Equal(new[] { "st_a", "st_b" }, violation.EntityIds.ToArray());
        Assert.Equal("Stations st_a and st_b footprints overlap.", violation.Message);
        Assert.Equal("Move stations st_a and st_b apart so that their footprints no longer intersect.", violation.FixHint);
        Assert.Null(violation.GapMm);
        Assert.Null(violation.RequiredMm);

        PlantGeometryPairResult pair = PlantGeometryService.EvaluatePair(plant.EnumerateStations().ElementAt(0), plant.EnumerateStations().ElementAt(1));
        Assert.True(pair.Overlaps);
        Assert.Equal(0.0, pair.EdgeGapMm);
        Assert.False(pair.ClearanceSatisfied);
    }

    [Fact]
    public void CheckLayout_RotatedFootprints_UseRotatedEdgeGap()
    {
        // 2000×400 rotated 90° → 400 along X (X ∈ [-200, 200]); clearance 300.
        PlantStation a = Station("st_a", 0, 0, 2000, 400, rot: 90, clearance: 300);
        // 1000×1000 at X=800 → starts at X=300 → gap 100 (required max(300, 100) = 300).
        PlantStation close = Station("st_b", 800, 0, 1000, 1000, clearance: 100);
        PlantGeometryPairResult pair = PlantGeometryService.EvaluatePair(a, close);
        Assert.False(pair.Overlaps);
        Assert.Equal(100.0, pair.EdgeGapMm, 6);
        Assert.Equal(300.0, pair.RequiredClearanceMm, 6);
        Assert.False(pair.ClearanceSatisfied);
        var violation = Assert.Single(PlantGeometryService.CheckLayout(PlantWith(a, close)));
        Assert.Equal("LAYOUT_CLEARANCE_VIOLATION", violation.Code);

        // Moving to X=1000 gives exactly the required 300 → satisfied.
        Assert.Empty(PlantGeometryService.CheckLayout(PlantWith(a, Station("st_b", 1000, 0, 1000, 1000, clearance: 100))));

        // Rotating the obstacle 45° changes its footprint, so the gap shrinks (X ≈ 292.9 leftmost corner − 200 = 92.9 mm).
        PlantStation angled = Station("st_c", 1000, 0, 1000, 1000, rot: 45, clearance: 0);
        PlantGeometryPairResult angledPair = PlantGeometryService.EvaluatePair(a, angled);
        Assert.False(angledPair.Overlaps);
        Assert.True(angledPair.EdgeGapMm > 0.0);
        Assert.True(angledPair.EdgeGapMm < 300.0);
        Assert.False(angledPair.ClearanceSatisfied);
        Assert.Equal(PlantGeometryService.Distance(Obb(a), Obb(angled)), angledPair.EdgeGapMm, 9);
    }

    [Fact]
    public void Aisles_ReportWidthBelowMin_AndAreAppendedAfterStationViolations()
    {
        var aisles = new[]
        {
            new ScenarioAisle { Id = "aisle_1", Name = "Main aisle", Width = 1000, MinWidth = 1200 },
            new ScenarioAisle { Id = "aisle_2", Width = 1200, MinWidth = 1200 },
            new ScenarioAisle { Id = "aisle_3", Width = 900 },
            null!
        };

        var aisleViolations = PlantGeometryService.CheckAisles(aisles);
        var violation = Assert.Single(aisleViolations);
        Assert.Equal("AISLE_WIDTH_BELOW_MIN", violation.Code);
        Assert.Equal(new[] { "aisle_1" }, violation.EntityIds.ToArray());
        Assert.Equal(1000.0, violation.GapMm!.Value, 6);
        Assert.Equal(1200.0, violation.RequiredMm!.Value, 6);
        Assert.Equal("Aisle aisle_1 is 1000 mm wide but requires at least 1200 mm.", violation.Message);
        Assert.Contains("Widen aisle_1", violation.FixHint);

        Assert.Empty(PlantGeometryService.CheckAisles(null));

        PlantLayout plant = PlantWith(Station("st_a", 0, 0), Station("st_b", 200, 0));
        var combined = PlantGeometryService.CheckLayout(plant, aisles);
        Assert.Equal(new[] { "LAYOUT_FOOTPRINT_OVERLAP", "AISLE_WIDTH_BELOW_MIN" }, combined.Select(v => v.Code).ToArray());
    }

    // ---------- bbox + export ----------

    [Fact]
    public void QueryBbox_UsesRotatedAabbBaseElevationAndModelHeightOrFallback()
    {
        var library = EquipmentLibrary.LoadDefault();
        // vmc850: 2400 (X) × 2200 (Z), height 2400. Rotated 90° → X extent 2200, Z extent 2400.
        PlantLayout plant = PlantWith(Station("st_10", 1200, -3000, 2400, 2200, rot: 90, clearance: 1000, y: 250, modelId: "eq.cnc.vmc850@1.2.0"));

        StationBoundingBox box = PlantGeometryService.QueryBbox(plant, "st_10", library)!;
        Assert.Equal("st_10", box.StationId);
        Assert.Equal(new[] { 100.0, 250.0, -4200.0 }, box.Min.Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { 2300.0, 2650.0, -1800.0 }, box.Max.Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { 2200.0, 2400.0, 2400.0 }, box.Size.Select(v => Math.Round(v, 6)).ToArray());

        // Without the library (unknown model) the placeholder fallback height 1800 mm is used.
        StationBoundingBox fallback = PlantGeometryService.QueryBbox(plant, "st_10")!;
        Assert.Equal(250.0, fallback.Min[1], 6);
        Assert.Equal(2050.0, fallback.Max[1], 6);
        Assert.Equal(1800.0, fallback.Size[1], 6);

        Assert.Null(PlantGeometryService.QueryBbox(plant, "st_missing", library));
        Assert.Equal(2400.0, PlantGeometryService.EnvelopeHeight(plant.EnumerateStations().Single(), library), 6);
        Assert.Equal(1800.0, PlantGeometryService.EnvelopeHeight(plant.EnumerateStations().Single()), 6);
    }

    [Fact]
    public void ExportGeometry_BuildsStationsPairsAisles_AndJsonRoundTrips()
    {
        PlantStation a = Station("st_10", 0, 0, 1000, 1000, clearance: 100);
        PlantStation b = Station("st_20", 1300, 0, 800, 600, rot: 30, clearance: 200);
        PlantLayout plant = PlantWith(a, b);
        var aisles = new[] { new ScenarioAisle { Id = "aisle_1", Name = "Aisle", Width = 1500, MinWidth = 1200 } };

        PlantGeometryExport doc = PlantGeometryService.ExportGeometry(plant, null, aisles);

        Assert.Equal("1.0", doc.SchemaVersion);
        Assert.Equal("mm", doc.Units);
        Assert.Equal("Y", doc.UpAxis);
        Assert.Equal("plant_test", doc.PlantId);
        Assert.Equal("Test Plant", doc.PlantName);
        Assert.Equal(2, doc.Stations.Count);

        StationGeometryExport first = doc.Stations[0];
        Assert.Equal("st_10", first.StationId);
        Assert.Equal("zone_1", first.ZoneId);
        Assert.Equal("line_1", first.LineId);
        Assert.Equal("eq.test@1.0.0", first.ModelId);
        Assert.Equal(new[] { 0.0, 0.0, 0.0 }, first.Position);
        Assert.Equal(0.0, first.RotationYDeg);
        Assert.Equal(new[] { 1000.0, 1000.0 }, first.FootprintSize);
        Assert.Equal(100.0, first.Clearance);
        Assert.Equal(1800.0, first.Height);
        Assert.Equal(4, first.Corners.Length);
        Assert.Equal(new[] { 500.0, 500.0 }, first.Corners[0].Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { -500.0, 500.0 }, first.Corners[1].Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { -500.0, -500.0 }, first.Corners[2].Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { 500.0, -500.0 }, first.Corners[3].Select(v => Math.Round(v, 6)).ToArray());
        Assert.Equal(new[] { -500.0, -500.0, 500.0, 500.0 }, first.FootprintAabb);
        Assert.Equal(new[] { -500.0, 0.0, -500.0 }, first.AabbMin);
        Assert.Equal(new[] { 500.0, 1800.0, 500.0 }, first.AabbMax);

        StationGeometryExport second = doc.Stations[1];
        Assert.Equal(30.0, second.RotationYDeg);
        // corner (+w,+d) = centre + 400 * (cos30, sin30) + 300 * (-sin30, cos30)
        double cx = 1300 + 400 * Math.Cos(30 * Math.PI / 180) - 300 * Math.Sin(30 * Math.PI / 180);
        double cz = 400 * Math.Sin(30 * Math.PI / 180) + 300 * Math.Cos(30 * Math.PI / 180);
        Assert.Equal(cx, second.Corners[0][0], 6);
        Assert.Equal(cz, second.Corners[0][1], 6);
        // Leftmost corner of the 30°-rotated 800×600 box is X = 1300 − 400 cos30 − 300 sin30; A's right edge is X = 500.
        double expectedGap = 1300 - 400 * Math.Cos(30 * Math.PI / 180) - 300 * Math.Sin(30 * Math.PI / 180) - 500;
        Assert.Equal(expectedGap, PlantGeometryService.Distance(Obb(a), Obb(b)), 6);

        var pair = Assert.Single(doc.Pairs);
        Assert.Equal("st_10", pair.StationA);
        Assert.Equal("st_20", pair.StationB);
        Assert.False(pair.Overlaps);
        Assert.Equal(PlantGeometryService.Distance(Obb(a), Obb(b)), pair.EdgeGapMm, 9);
        Assert.Equal(200.0, pair.RequiredClearanceMm, 6);
        Assert.True(pair.ClearanceSatisfied);

        var aisle = Assert.Single(doc.Aisles);
        Assert.Equal("aisle_1", aisle.Id);
        Assert.True(aisle.Satisfied);
        Assert.Equal(1500.0, aisle.WidthMm);
        Assert.Equal(1200.0, aisle.MinWidthMm);
        Assert.Empty(doc.Violations);

        // JSON shape + round trip.
        string json = PlantGeometryService.ExportGeometryJson(plant, null, aisles);
        Assert.Contains("\"schemaVersion\": \"1.0\"", json);
        Assert.Contains("\"stations\":", json);
        Assert.Contains("\"corners\":", json);
        Assert.Contains("\"footprintAabb\":", json);
        Assert.Contains("\"aabbMin\":", json);
        Assert.Contains("\"pairs\":", json);
        Assert.Contains("\"edgeGapMm\":", json);
        Assert.Contains("\"requiredClearanceMm\":", json);
        Assert.Contains("\"aisles\":", json);
        Assert.Contains("\"violations\":", json);
        Assert.DoesNotContain("\"fixHint\"", json); // null optional fields are omitted

        PlantGeometryExport parsed = PlantGeometryService.ParseGeometryJson(json);
        Assert.Equal(2, parsed.Stations.Count);
        Assert.Equal("st_20", parsed.Stations[1].StationId);
        Assert.Equal(second.Corners[0][0], parsed.Stations[1].Corners[0][0], 6);
        Assert.Equal(pair.EdgeGapMm, parsed.Pairs[0].EdgeGapMm, 9);
        Assert.Equal(1500.0, parsed.Aisles[0].WidthMm);
        Assert.Empty(parsed.Violations);
        Assert.Throws<InvalidOperationException>(() => PlantGeometryService.ParseGeometryJson("  "));
    }

    [Fact]
    public void ExportGeometry_IncludesViolations_WithGapAndRequirement()
    {
        PlantLayout plant = PlantWith(
            Station("st_10", 0, 0, clearance: 500),
            Station("st_20", 1500, 0, clearance: 500),
            Station("st_30", 1600, 0, clearance: 500));
        var aisles = new[] { new ScenarioAisle { Id = "aisle_1", Width = 900, MinWidth = 1000 } };

        PlantGeometryExport doc = PlantGeometryService.ExportGeometry(plant, null, aisles);

        Assert.Equal(3, doc.Pairs.Count);
        Assert.Equal(new[] { "LAYOUT_FOOTPRINT_OVERLAP", "AISLE_WIDTH_BELOW_MIN" }, doc.Violations.Select(v => v.Code).ToArray());
        // st_20 and st_30 overlap; st_10 vs st_20 has 500 gap (== required 500, ok); st_10 vs st_30 has 600 gap (ok).
        Assert.Equal(new[] { "st_20", "st_30" }, doc.Violations[0].EntityIds.ToArray());
        Assert.False(doc.Aisles[0].Satisfied);

        string json = PlantGeometryService.ExportGeometryJson(plant, null, aisles);
        PlantGeometryExport parsed = PlantGeometryService.ParseGeometryJson(json);
        Assert.Equal(doc.Violations.Count, parsed.Violations.Count);
        Assert.Contains("\"fixHint\"", json);
        Assert.Equal(600.0, parsed.Pairs[1].EdgeGapMm, 6);
        Assert.True(parsed.Pairs[1].ClearanceSatisfied);
        Assert.True(parsed.Pairs[2].Overlaps);
        Assert.Equal(0.0, parsed.Pairs[2].EdgeGapMm, 6);
        Assert.False(parsed.Pairs[2].ClearanceSatisfied);
    }

    // ---------- Scenario v1 parity ----------

    [Fact]
    public void ScenarioV1Mapper_ExportsTransformFootprintAndClearance_Faithfully()
    {
        PlantLayout plant = PlantLayout.Create("Export Plant", "plant_export");
        PlantZone zone = plant.AddZone("Zone A");
        PlantLine line = plant.AddLine(zone.Id, "Line A");
        PlantStation station = plant.AddStation(line.Id, "eq.cnc.vmc850@1.2.0", "VMC #1");
        station.Transform = StationTransform.At(1234.5f, 25f, -678f, rotY: 37.5f, scale: 2f);
        station.Footprint = StationFootprint.Create(2000f, 1500f, clearance: 750f);
        PlantStation plain = plant.AddStation(line.Id, "eq.conveyor.belt@1.0.0", "Belt #1");
        plain.Transform = StationTransform.At(4000f, 0f, 0f);
        plain.Footprint = StationFootprint.Create(3000f, 900f, clearance: 0f);

        ScenarioV1 scenario = ScenarioV1Mapper.ToScenario(plant);
        ScenarioStation exported = scenario.Zones.Single().Lines.Single().Stations[0];
        Assert.Equal(new Vector3D<float>(1234.5f, 25f, -678f), exported.Transform.Pos);
        Assert.Equal(37.5f, exported.Transform.RotY);
        Assert.Equal(2f, exported.Transform.Scale);
        Assert.Equal(37.5f, exported.Transform.RotationY);
        Assert.Equal(2f, exported.Transform.EffectiveScale);
        Assert.Equal(new Vector2D<float>(2000f, 1500f), exported.Footprint.Size);
        Assert.Equal(750f, exported.Footprint.Clearance);
        Assert.Equal(750f, exported.Footprint.EffectiveClearance);

        // Defaults stay omitted (scale 1 → null, clearance 0 → null) so the JSON round-trip is stable.
        ScenarioStation exportedPlain = scenario.Zones.Single().Lines.Single().Stations[1];
        Assert.Null(exportedPlain.Transform.Scale);
        Assert.Null(exportedPlain.Footprint.Clearance);
        Assert.Equal(new Vector3D<float>(4000f, 0f, 0f), exportedPlain.Transform.Pos);
        Assert.Equal(1f, exportedPlain.Transform.EffectiveScale);

        // JSON round-trip keeps the geometry fields.
        string json = ScenarioV1Json.Serialize(scenario);
        Assert.Contains("\"rotY\": 37.5", json);
        Assert.Contains("\"clearance\": 750", json);
        ScenarioV1 reloaded = ScenarioV1Json.Parse(json);
        ScenarioStation reloadedStation = reloaded.Zones.Single().Lines.Single().Stations[0];
        Assert.Equal(exported.Transform.Pos, reloadedStation.Transform.Pos);
        Assert.Equal(exported.Footprint.Size, reloadedStation.Footprint.Size);
        Assert.Equal(exported.Transform.Scale, reloadedStation.Transform.Scale);
        Assert.Equal(exported.Footprint.Clearance, reloadedStation.Footprint.Clearance);

        // Mapping the scenario back to a plant preserves the exact same geometry export.
        ScenarioImportResult back = ScenarioV1Mapper.ToPlantLayout(reloaded, EquipmentLibrary.LoadDefault());
        Assert.Empty(back.Issues);
        PlantGeometryExport originalGeometry = PlantGeometryService.ExportGeometry(plant);
        PlantGeometryExport roundTrippedGeometry = PlantGeometryService.ExportGeometry(back.Plant);
        Assert.Equal(originalGeometry.Stations.Count, roundTrippedGeometry.Stations.Count);
        for (int i = 0; i < originalGeometry.Stations.Count; i++)
        {
            StationGeometryExport expected = originalGeometry.Stations[i];
            StationGeometryExport actual = roundTrippedGeometry.Stations[i];
            Assert.Equal(expected.StationId, actual.StationId);
            Assert.Equal(expected.Position, actual.Position);
            Assert.Equal(expected.RotationYDeg, actual.RotationYDeg, 5);
            Assert.Equal(expected.FootprintSize, actual.FootprintSize);
            Assert.Equal(expected.Clearance, actual.Clearance);
            for (int c = 0; c < 4; c++)
            {
                Assert.Equal(expected.Corners[c][0], actual.Corners[c][0], 5);
                Assert.Equal(expected.Corners[c][1], actual.Corners[c][1], 5);
            }
        }
    }

    // ---------- MainViewModel export entry point ----------

    [Fact]
    public void MainViewModel_ExportGeometryToPath_WritesGeometryOrFailsWithoutPlant()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        string dir = Path.Combine(Path.GetTempPath(), "vp-geom-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var vm = new MainViewModel(new SceneService());
            string path = Path.Combine(dir, "nested", "plant-geometry.json");
            Assert.False(vm.ExportGeometryToPath(path));
            Assert.False(File.Exists(path));

            vm.Plant.AddZone();
            vm.Plant.AddLine();
            Assert.NotNull(vm.Plant.AddStation("eq.cnc.vmc850@1.2.0"));
            StationInspectorViewModel inspector = vm.Plant.StationInspector!;
            inspector.PosX = 1000f;
            inspector.PosZ = 2000f;

            Assert.True(vm.ExportGeometryToPath(path));
            Assert.True(File.Exists(path));
            PlantGeometryExport doc = PlantGeometryService.ParseGeometryJson(File.ReadAllText(path));
            StationGeometryExport station = Assert.Single(doc.Stations);
            Assert.Equal("st_10", station.StationId);
            Assert.Equal("eq.cnc.vmc850@1.2.0", station.ModelId);
            Assert.Equal(new[] { 1000.0, 0.0, 2000.0 }, station.Position);
            Assert.Equal(new[] { 2400.0, 2200.0 }, station.FootprintSize);
            Assert.Equal(1000.0, station.Clearance);
            Assert.Equal(2400.0, station.Height);
            Assert.Equal(new[] { -200.0, 0.0, 900.0 }, station.AabbMin);
            Assert.Equal(new[] { 2200.0, 2400.0, 3100.0 }, station.AabbMax);
            Assert.Empty(doc.Violations);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
