using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using Xunit.Abstractions;

namespace VirtualPathCore.Tests;

/// <summary>Uniform-grid <see cref="PlantSpatialIndex"/> queries over a 300-station layout.</summary>
public class PlantSpatialIndexTests
{
    private const int Columns = 20;
    private const int Rows = 15;
    private const float Spacing = 6f;
    private const float HalfWidth = 1.2f;
    private const float HalfDepth = 1.0f;
    private const float Clearance = 0.6f;
    private const float Height = 1.8f;

    private readonly ITestOutputHelper _output;

    public PlantSpatialIndexTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static string Id(int ix, int iz) => $"st_{iz * Columns + ix:000}";

    private static PlantSpatialEntry Entry(int ix, int iz)
    {
        int index = iz * Columns + ix;
        float rotation = index % 3 == 0 ? 90f : 0f; // every third station is rotated a quarter turn
        return new PlantSpatialEntry(
            StationId: Id(ix, iz),
            Center: new Vector3D<float>(ix * Spacing, 0f, iz * Spacing),
            HalfWidth: HalfWidth,
            HalfDepth: HalfDepth,
            RotationYDegrees: rotation,
            BaseY: 0f,
            Height: Height,
            ModelId: "eq.conveyor.belt@1.0.0",
            ZoneId: "zone_1",
            LineId: "line_1",
            Name: $"{Id(ix, iz)} name",
            ClearanceHalfWidth: Clearance,
            ClearanceHalfDepth: Clearance);
    }

    private static List<PlantSpatialEntry> BuildEntries()
    {
        var list = new List<PlantSpatialEntry>(Columns * Rows);
        for (int iz = 0; iz < Rows; iz++)
        for (int ix = 0; ix < Columns; ix++)
            list.Add(Entry(ix, iz));
        return list;
    }

    private static PlantSpatialIndex BuildIndex() => new(BuildEntries(), cellSize: 4f);

    // ---------- reference geometry (independent brute-force implementation) ----------

    private static (float LocalX, float LocalZ) ToLocal(PlantSpatialEntry e, float x, float z)
    {
        float rad = e.RotationYDegrees * (MathF.PI / 180f);
        float c = MathF.Cos(rad), s = MathF.Sin(rad);
        float dx = x - e.Center.X, dz = z - e.Center.Z;
        return (dx * c - dz * s, dx * s + dz * c);
    }

    private static float FootprintDistance(PlantSpatialEntry e, float x, float z, bool pad)
    {
        var (lx, lz) = ToLocal(e, x, z);
        float hw = e.HalfWidth + (pad ? e.ClearanceHalfWidth : 0f);
        float hd = e.HalfDepth + (pad ? e.ClearanceHalfDepth : 0f);
        float ox = MathF.Max(MathF.Abs(lx) - hw, 0f);
        float oz = MathF.Max(MathF.Abs(lz) - hd, 0f);
        return MathF.Sqrt(ox * ox + oz * oz);
    }

    private static bool FootprintContains(PlantSpatialEntry e, float x, float z, bool pad = false)
    {
        var (lx, lz) = ToLocal(e, x, z);
        float hw = e.HalfWidth + (pad ? e.ClearanceHalfWidth : 0f);
        float hd = e.HalfDepth + (pad ? e.ClearanceHalfDepth : 0f);
        return MathF.Abs(lx) <= hw + 1e-4f && MathF.Abs(lz) <= hd + 1e-4f;
    }

    private static bool FootprintIntersectsBox(PlantSpatialEntry e, float minX, float maxX, float minZ, float maxZ)
    {
        // Sample-based conservative SAT: test the box corners against the OBB and the OBB corners against the AABB,
        // plus the separating-axis projections of both shapes.
        float bcx = (minX + maxX) * 0.5f, bcz = (minZ + maxZ) * 0.5f;
        float ex = (maxX - minX) * 0.5f, ez = (maxZ - minZ) * 0.5f;
        float rad = e.RotationYDegrees * (MathF.PI / 180f);
        float c = MathF.Cos(rad), s = MathF.Sin(rad);
        float ac = MathF.Abs(c), asn = MathF.Abs(s);
        float dx = e.Center.X - bcx, dz = e.Center.Z - bcz;
        if (MathF.Abs(dx) > ex + e.HalfWidth * ac + e.HalfDepth * asn + 1e-4f) return false;
        if (MathF.Abs(dz) > ez + e.HalfWidth * asn + e.HalfDepth * ac + 1e-4f) return false;
        if (MathF.Abs(dx * c - dz * s) > e.HalfWidth + ex * ac + ez * asn + 1e-4f) return false;
        if (MathF.Abs(dx * s + dz * c) > e.HalfDepth + ex * asn + ez * ac + 1e-4f) return false;
        return true;
    }

    private static float? RayHitDistance(PlantSpatialEntry e, Vector3D<float> origin, Vector3D<float> direction, bool pad = false)
    {
        float len = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        float dx = direction.X / len, dz = direction.Z / len;
        var (lox, loz) = ToLocal(e, origin.X, origin.Z);
        float rad = e.RotationYDegrees * (MathF.PI / 180f);
        float c = MathF.Cos(rad), s = MathF.Sin(rad);
        float ldx = dx * c - dz * s, ldz = dx * s + dz * c;
        float hw = e.HalfWidth + (pad ? e.ClearanceHalfWidth : 0f);
        float hd = e.HalfDepth + (pad ? e.ClearanceHalfDepth : 0f);
        float tMin = 0f, tMax = float.MaxValue;
        foreach (var (o, d, h) in new[] { (lox, ldx, hw), (loz, ldz, hd) })
        {
            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < -h || o > h) return null;
                continue;
            }
            float t1 = (-h - o) / d, t2 = (h - o) / d;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tMin = MathF.Max(tMin, t1);
            tMax = MathF.Min(tMax, t2);
            if (tMin > tMax) return null;
        }
        return tMin;
    }

    // ---------- construction ----------

    [Fact]
    public void EmptyIndex_QueriesAreSafe()
    {
        var index = new PlantSpatialIndex(Array.Empty<PlantSpatialEntry>());
        Assert.Equal(0, index.Count);
        Assert.Equal(0, index.CellCount);
        Assert.Empty(index.QueryRadius(Vector3D<float>.Zero, 100f));
        Assert.Empty(index.QueryBox(new Vector3D<float>(-10, 0, -10), new Vector3D<float>(10, 10, 10)));
        Assert.Null(index.PointInStation(Vector3D<float>.Zero));
        Assert.Null(index.RaycastNearest(Vector3D<float>.Zero, new Vector3D<float>(1, 0, 0), out float distance));
        Assert.Equal(0f, distance);
        Assert.False(index.TryRaycastNearest(Vector3D<float>.Zero, new Vector3D<float>(1, 0, 0), out _));
        Assert.Equal(0f, index.QueryRadius(Vector3D<float>.Zero, -1f).Count);
        Assert.Empty(index.QueryRadius(Vector3D<float>.Zero, float.NaN));
    }

    [Fact]
    public void FromPlant_UsesSameFootprintAndClearanceAsSceneSpecs()
    {
        var plant = PlantLayout.Create("Index plant", "plant_index");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        var a = plant.AddStation(line.Id, "eq.conveyor.belt@1.0.0", "Belt A", "st_a");
        a.Transform = StationTransform.At(4000f, 200f, 6000f, rotY: 90f);
        a.Footprint = StationFootprint.Create(3000f, 900f, 600f);
        var b = plant.AddStation(line.Id, "eq.cnc.lathe@2.1.0", "Lathe B", "st_b");
        b.Transform = StationTransform.At(-2000f, 0f, -1000f, rotY: 0f);
        b.Footprint = StationFootprint.Create(2600f, 2000f, 1000f);
        var library = EquipmentLibrary.LoadDefault();

        var index = PlantSpatialIndex.FromPlant(plant, library);
        Assert.Equal(2, index.Count);
        var entryA = index.Entries.Single(e => e.StationId == "st_a");
        Assert.Equal(4.0f, entryA.Center.X, 3);
        Assert.Equal(0.2f, entryA.BaseY, 3);
        Assert.Equal(6.0f, entryA.Center.Z, 3);
        Assert.Equal(1.5f, entryA.HalfWidth, 3);
        Assert.Equal(0.45f, entryA.HalfDepth, 3);
        Assert.Equal(90f, entryA.RotationYDegrees, 3);
        Assert.Equal(0.85f, entryA.Height, 3);
        Assert.Equal(0.6f, entryA.ClearanceHalfWidth, 3);
        Assert.Equal(0.6f, entryA.ClearanceHalfDepth, 3);
        Assert.Equal("zone_1", entryA.ZoneId);
        Assert.Equal("line_1", entryA.LineId);
        Assert.Equal("eq.conveyor.belt@1.0.0", entryA.ModelId);

        var entryB = index.Entries.Single(e => e.StationId == "st_b");

        // st_a is rotated 90°: footprint x∈[3.55, 4.45], z∈[4.5, 7.5] (3.0 along local X → world Z, 0.9 along local Z → world X).
        // st_b at (-2, -1) is axis-aligned with half extents 1.3 × 1.0 (plus 1.0 clearance).
        var bounds = index.Bounds;
        Assert.Equal(4.0f + 1.05f, bounds.Max.X, 3);   // AABB half X = 0.45 + 0.6 clearance
        Assert.Equal(6.0f + 2.1f, bounds.Max.Z, 3);    // AABB half Z = 1.5 + 0.6 clearance
        Assert.Equal(-2.0f - 2.3f, bounds.Min.X, 3);   // st_b half width 1.3 + 1.0 clearance
        Assert.Equal(-1.0f - 2.0f, bounds.Min.Z, 3);   // st_b half depth 1.0 + 1.0 clearance
        Assert.Equal(0f, bounds.Min.Y, 3);
        Assert.Equal(1.8f, bounds.Max.Y, 3);           // st_b model height 1800 mm
        Assert.Equal(1.8f, entryB.Height, 3);          // footprint override changes width/depth, height comes from the model

        // Hit tests use the station footprint: centre of st_a, inside the rotated long axis, outside in X, gap between stations.
        Assert.Equal("st_a", index.PointInStation(new Vector3D<float>(4.0f, 0.5f, 6.0f))!.StationId);
        Assert.Equal("st_a", index.PointInStation(new Vector3D<float>(4.4f, 0.5f, 7.3f))!.StationId);
        Assert.Null(index.PointInStation(new Vector3D<float>(4.6f, 0.5f, 6.0f)));
        Assert.Null(index.PointInStation(new Vector3D<float>(1.0f, 0.5f, 3.0f)));
        Assert.Equal("st_b", index.PointInStation(new Vector3D<float>(-2.0f, 0.5f, -1.0f))!.StationId);
        Assert.Null(PlantSpatialIndex.FromPlant(null, library).PointInStation(Vector3D<float>.Zero));
    }

    [Fact]
    public void Builds300StationIndex_BoundsCellsAndEdgeCases()
    {
        var entries = BuildEntries();
        var index = new PlantSpatialIndex(entries, cellSize: 4f);

        Assert.Equal(300, index.Count);
        Assert.True(index.CellCount > 0 && index.CellCount <= entries.Count * 4);
        Assert.Equal(4f, index.CellSize);

        // Bounds include clearance pads and heights.
        var bounds = index.Bounds;
        Assert.Equal(0f, bounds.Min.Y, 3);
        Assert.Equal(Height, bounds.Max.Y, 3);
        float expectedMinX = entries.Min(e => e.Center.X - e.ClearanceAabbHalfExtents().X);
        float expectedMaxX = entries.Max(e => e.Center.X + e.ClearanceAabbHalfExtents().X);
        float expectedMinZ = entries.Min(e => e.Center.Z - e.ClearanceAabbHalfExtents().Z);
        float expectedMaxZ = entries.Max(e => e.Center.Z + e.ClearanceAabbHalfExtents().Z);
        Assert.Equal(expectedMinX, bounds.Min.X, 3);
        Assert.Equal(expectedMaxX, bounds.Max.X, 3);
        Assert.Equal(expectedMinZ, bounds.Min.Z, 3);
        Assert.Equal(expectedMaxZ, bounds.Max.Z, 3);

        // Invalid cell size falls back to the default.
        Assert.Equal(PlantSpatialIndex.DefaultCellSize, new PlantSpatialIndex(entries, cellSize: -3f).CellSize);
    }

    // ---------- point queries ----------

    [Fact]
    public void PointInStation_RespectsOrientationFootprint()
    {
        var index = BuildIndex();

        // st_005 at column 5 is axis-aligned: footprint x∈[28.8, 31.2], z∈[-1, 1].
        Assert.Equal("st_005", index.PointInStation(new Vector3D<float>(30f, 0f, 0f))!.StationId);
        Assert.Equal("st_005", index.PointInStation(new Vector3D<float>(31.1f, 0f, 0.95f))!.StationId);
        Assert.Null(index.PointInStation(new Vector3D<float>(30f, 0f, 1.05f)));
        Assert.Null(index.PointInStation(new Vector3D<float>(3f, 0f, 3f)));

        // st_003 at column 3 is rotated 90°: footprint x∈[17, 19], z∈[-1.2, 1.2].
        Assert.Equal("st_003", index.PointInStation(new Vector3D<float>(18f, 0f, 1.1f))!.StationId);
        Assert.Null(index.PointInStation(new Vector3D<float>(18f, 0f, 1.25f)));
        Assert.Null(index.PointInStation(new Vector3D<float>(19.05f, 0f, 0f)));
        Assert.Equal("st_003", index.PointInStation(new Vector3D<float>(18f, 0f, 0f))!.StationId);

        // Clearance pads extend the hit area when requested (footprint ends at x=31.2, pad at 31.8).
        Assert.Null(index.PointInStation(new Vector3D<float>(31.7f, 0f, 0f)));
        Assert.Equal("st_005", index.PointInStation(new Vector3D<float>(31.7f, 0f, 0f), includeClearance: true)!.StationId);

        // Y is ignored for the floor-plane footprint test.
        Assert.Equal("st_005", index.PointInStation(new Vector3D<float>(30f, 99f, 0f))!.StationId);

        // Overlapping footprints resolve to the station with the nearest centre (ties by id).
        var overlap = new PlantSpatialIndex(new[]
        {
            new PlantSpatialEntry("st_b", new Vector3D<float>(0.6f, 0, 0), 1.5f, 1.5f, 0, 0, 2f),
            new PlantSpatialEntry("st_a", new Vector3D<float>(-0.6f, 0, 0), 1.5f, 1.5f, 0, 0, 2f),
            new PlantSpatialEntry("st_c", new Vector3D<float>(0.2f, 0, 0), 1.5f, 1.5f, 0, 0, 2f)
        });
        Assert.Equal("st_c", overlap.PointInStation(new Vector3D<float>(0.2f, 0, 0))!.StationId);
        Assert.Equal("st_b", overlap.PointInStation(new Vector3D<float>(0.5f, 0, 0))!.StationId);
        // (-0.2, 1.2) is equidistant to st_a and st_c (both 1.265) → the ordinal smaller id wins.
        Assert.Equal("st_a", overlap.PointInStation(new Vector3D<float>(-0.2f, 0, 1.2f))!.StationId);
    }

    // ---------- radius queries ----------

    [Fact]
    public void QueryRadius_ReturnsFootprintHitsSortedByDistanceThenId()
    {
        var index = BuildIndex();

        // Inside a footprint the distance is zero.
        var inside = index.QueryRadius(new Vector3D<float>(30f, 0f, 0f), 0.5f);
        Assert.Equal(new[] { "st_005" }, inside.Select(e => e.StationId).ToArray());

        // Footprint st_005 rect x∈[28.8,31.2], z∈[-1,1]; query point (32.2, 2.2) → dx=1.0, dz=1.2 → 1.562.
        var point = new Vector3D<float>(32.2f, 0f, 2.2f);
        Assert.Empty(index.QueryRadius(point, 1.5f));
        Assert.Equal(new[] { "st_005" }, index.QueryRadius(point, 1.6f).Select(e => e.StationId).ToArray());

        // Clearance pad makes the same query much closer: pad rect x∈[28.2,31.8], z∈[-1.6,1.6] → dx=0.4, dz=0.6 → 0.721.
        Assert.Equal(new[] { "st_005" }, index.QueryRadius(point, 0.75f, includeClearance: true).Select(e => e.StationId).ToArray());
        Assert.Empty(index.QueryRadius(point, 0.7f, includeClearance: true));

        // Sorted by distance: from (3, 0) → st_001 (dx 1.8), then st_000 (rotated: x max 1.0 → 2.0).
        var sorted = index.QueryRadius(new Vector3D<float>(3f, 0f, 0f), 5f);
        Assert.Equal(new[] { "st_001", "st_000" }, sorted.Select(e => e.StationId).ToArray());
        Assert.Equal(1.8f, FootprintDistance(sorted[0], 3f, 0f, false), 3);
        Assert.Equal(2.0f, FootprintDistance(sorted[1], 3f, 0f, false), 3);

        // Huge radius returns every station, sorted deterministically by (distance, id).
        var all = index.QueryRadius(new Vector3D<float>(0f, 0f, 0f), 1000f);
        Assert.Equal(300, all.Count);
        for (int i = 1; i < all.Count; i++)
        {
            float prev = FootprintDistance(all[i - 1], 0f, 0f, false);
            float cur = FootprintDistance(all[i], 0f, 0f, false);
            Assert.True(cur > prev - 1e-4f, $"not sorted at {i}: {prev} then {cur}");
        }
    }

    // ---------- box queries ----------

    [Fact]
    public void QueryBox_IntersectsOrientedFootprints()
    {
        var index = BuildIndex();

        // Single station st_005 (x 28.8..31.2, z -1..1).
        var one = index.QueryBox(new Vector3D<float>(28.5f, 0f, -0.5f), new Vector3D<float>(29.5f, 10f, 0.5f));
        Assert.Equal(new[] { "st_005" }, one.Select(e => e.StationId).ToArray());

        // Two stations in one strip: st_005 (to 31.2) and st_006 (from 34.8).
        var two = index.QueryBox(new Vector3D<float>(28f, 0f, -0.5f), new Vector3D<float>(35.5f, 0f, 0.5f));
        Assert.Equal(new[] { "st_005", "st_006" }, two.Select(e => e.StationId).ToArray());

        // Orientation matters: st_003 rotated 90° has x∈[17, 19], z∈[-1.2, 1.2]; an unrotated box would be x∈[16.8, 19.2], z∈[-1, 1].
        Assert.Empty(index.QueryBox(new Vector3D<float>(19.05f, 0f, -0.2f), new Vector3D<float>(19.5f, 0f, 0.2f)));
        var rotatedOnly = index.QueryBox(new Vector3D<float>(18.9f, 0f, 1.05f), new Vector3D<float>(19.05f, 0f, 1.15f));
        Assert.Equal(new[] { "st_003" }, rotatedOnly.Select(e => e.StationId).ToArray());

        // Min/max parameters may come in any order.
        var reversed = index.QueryBox(new Vector3D<float>(29.5f, 0f, 0.5f), new Vector3D<float>(28.5f, 0f, -0.5f));
        Assert.Equal(new[] { "st_005" }, reversed.Select(e => e.StationId).ToArray());

        // Whole grid.
        var all = index.QueryBox(new Vector3D<float>(-20f, 0f, -20f), new Vector3D<float>(200f, 0f, 200f));
        Assert.Equal(300, all.Count);
        Assert.Equal(all.Select(e => e.StationId).OrderBy(id => id, StringComparer.Ordinal).ToArray(), all.Select(e => e.StationId).ToArray());

        // Away from everything.
        Assert.Empty(index.QueryBox(new Vector3D<float>(-50f, 0f, -50f), new Vector3D<float>(-40f, 0f, -40f)));
        // Touching exactly the boundary counts as intersection (st_005 starts at z=-1).
        Assert.Equal(new[] { "st_005" }, index.QueryBox(new Vector3D<float>(29f, 0f, -2f), new Vector3D<float>(30f, 0f, -1f)).Select(e => e.StationId).ToArray());
    }

    // ---------- ray queries ----------

    [Fact]
    public void RaycastNearest_HandlesRowsRotationDistanceLimitAndVerticalRays()
    {
        var index = BuildIndex();

        // +X ray along row z=0: st_001 starts at x=4.8 (origin at 3.0 → distance 1.8).
        var hit = index.RaycastNearest(new Vector3D<float>(3f, 0f, 0f), new Vector3D<float>(1f, 0f, 0f), out float distance)!;
        Assert.NotNull(hit);
        Assert.Equal("st_001", hit.StationId);
        Assert.Equal(1.8f, distance, 3);
        Assert.True(index.TryRaycastNearest(new Vector3D<float>(3f, 0f, 0f), new Vector3D<float>(10f, 0f, 0f), out var rayHit));
        Assert.Equal("st_001", rayHit.Entry.StationId);
        Assert.Equal(1.8f, rayHit.Distance, 3); // direction is normalised internally
        Assert.Equal(4.8f, rayHit.Point.X, 3);
        Assert.Equal(0f, rayHit.Point.Y, 3);
        Assert.Equal(0f, rayHit.Point.Z, 3);

        // -X ray from x=40 hits st_006 (rotated: rect x 35..37, z -1.2..1.2) at distance 3.0.
        Assert.Equal("st_006", index.RaycastNearest(new Vector3D<float>(40f, 0f, 0f), new Vector3D<float>(-1f, 0f, 0f), out distance)!.StationId);
        Assert.Equal(3.0f, distance, 3);

        // Diagonal ray through st_000 (first entry x=-1 → t = 4√2 from (-5,-5) toward (0,0)).
        var diagonal = Vector3D.Normalize(new Vector3D<float>(1f, 0f, 1f));
        Assert.Equal("st_000", index.RaycastNearest(new Vector3D<float>(-5f, 0f, -5f), diagonal, out distance)!.StationId);
        Assert.Equal(4f * MathF.Sqrt(2f), distance, 3);

        // Ray elevated above the floor still hits the footprint in the XZ plane.
        Assert.Equal("st_001", index.RaycastNearest(new Vector3D<float>(3f, 12f, 0f), new Vector3D<float>(1f, 0f, 0f), out _)!.StationId);

        // Missing ray.
        Assert.Null(index.RaycastNearest(new Vector3D<float>(-5f, 0f, 300f), new Vector3D<float>(1f, 0f, 0f), out distance));
        Assert.Equal(0f, distance);
        Assert.Null(index.RaycastNearest(new Vector3D<float>(3f, 0f, 0f), new Vector3D<float>(1f, 0f, 0f), out _, maxDistance: 1.0f));
        Assert.Null(index.RaycastNearest(new Vector3D<float>(3f, 0f, 0f), new Vector3D<float>(0f, 0f, 0f), out _));
        Assert.Null(index.RaycastNearest(new Vector3D<float>(3f, 0f, 0f), new Vector3D<float>(1f, 0f, 0f), out _, maxDistance: -1f));

        // Vertical ray: footprint under the origin at distance 0.
        var vertical = index.RaycastNearest(new Vector3D<float>(30f, 9f, 0f), new Vector3D<float>(0f, -1f, 0f), out distance)!;
        Assert.NotNull(vertical);
        Assert.Equal("st_005", vertical.StationId);
        Assert.Equal(0f, distance, 3);
        Assert.Null(index.RaycastNearest(new Vector3D<float>(3f, 9f, 3f), new Vector3D<float>(0f, -1f, 0f), out _));

        // Clearance pad hit vs footprint miss: unrotated st_005 footprint x≤31.2, pad x≤31.8.
        var padOrigin = new Vector3D<float>(31.5f, 0f, 3f);
        Assert.Null(index.RaycastNearest(padOrigin, new Vector3D<float>(0f, 0f, -1f), out _));
        var padHit = index.RaycastNearest(padOrigin, new Vector3D<float>(0f, 0f, -1f), out distance, includeClearance: true)!;
        Assert.Equal("st_005", padHit.StationId);
        Assert.Equal(1.4f, distance, 3); // pad z max = 1.0 + 0.6 → 3.0 - 1.6

        // Origin inside a footprint → distance 0.
        Assert.Equal("st_005", index.RaycastNearest(new Vector3D<float>(30f, 0f, 0f), new Vector3D<float>(1f, 0f, 0f), out distance)!.StationId);
        Assert.Equal(0f, distance, 3);
    }

    // ---------- brute-force equivalence ----------

    [Fact]
    public void AllQueries_MatchBruteForceReference_OnDeterministicRandomInputs()
    {
        var entries = BuildEntries();
        var index = new PlantSpatialIndex(entries, cellSize: 4f);
        var rng = new Random(20261225);

        for (int trial = 0; trial < 80; trial++)
        {
            var point = new Vector3D<float>((float)(rng.NextDouble() * 140 - 15), 0f, (float)(rng.NextDouble() * 110 - 15));

            // PointInStation
            var expectedPoint = entries.Where(e => FootprintContains(e, point.X, point.Z)).OrderBy(e => (e.Center.X - point.X) * (e.Center.X - point.X) + (e.Center.Z - point.Z) * (e.Center.Z - point.Z)).ThenBy(e => e.StationId, StringComparer.Ordinal).FirstOrDefault();
            Assert.Equal(expectedPoint?.StationId, index.PointInStation(point)?.StationId);

            // QueryRadius (footprint and clearance)
            float radius = (float)(rng.NextDouble() * 8.0 + 0.2);
            foreach (bool pad in new[] { false, true })
            {
                var expectedRadius = entries
                    .Select(e => (e, d: FootprintDistance(e, point.X, point.Z, pad)))
                    .Where(t => t.d <= radius + 1e-4f)
                    .OrderBy(t => t.d).ThenBy(t => t.e.StationId, StringComparer.Ordinal)
                    .Select(t => t.e.StationId).ToArray();
                var actualRadius = index.QueryRadius(point, radius, pad).Select(e => e.StationId).ToArray();
                Assert.True(expectedRadius.SequenceEqual(actualRadius),
                    $"radius point=({point.X:F4},{point.Z:F4}) r={radius:F4} pad={pad} expected [{string.Join(",", expectedRadius)}] actual [{string.Join(",", actualRadius)}]");
            }

            // QueryBox
            float x0 = point.X - (float)(rng.NextDouble() * 12 + 0.1), x1 = point.X + (float)(rng.NextDouble() * 12 + 0.1);
            float z0 = point.Z - (float)(rng.NextDouble() * 12 + 0.1), z1 = point.Z + (float)(rng.NextDouble() * 12 + 0.1);
            var expectedBox = entries
                .Where(e => FootprintIntersectsBox(e, x0, x1, z0, z1))
                .Select(e => e.StationId).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            var actualBox = index.QueryBox(new Vector3D<float>(x0, 0f, z0), new Vector3D<float>(x1, 5f, z1)).Select(e => e.StationId).ToArray();
            Assert.True(expectedBox.SequenceEqual(actualBox),
                $"box x∈[{x0:F5},{x1:F5}] z∈[{z0:F5},{z1:F5}] expected [{string.Join(",", expectedBox)}] actual [{string.Join(",", actualBox)}]");
        }

        for (int trial = 0; trial < 120; trial++)
        {
            // Rays aimed at random targets inside the grid, plus rays that mostly miss.
            var origin = new Vector3D<float>((float)(rng.NextDouble() * 160 - 20), (float)(rng.NextDouble() * 6), (float)(rng.NextDouble() * 130 - 20));
            var target = new Vector3D<float>((float)(rng.NextDouble() * 130 - 10), (float)(rng.NextDouble() * 3), (float)(rng.NextDouble() * 100 - 10));
            var dir = trial % 5 == 0 ? new Vector3D<float>((float)(rng.NextDouble() - 0.5), 0f, (float)(rng.NextDouble() - 0.5)) : target - origin;
            if (dir.LengthSquared < 1e-6f) continue;

            float bestT = float.PositiveInfinity;
            string? bestId = null;
            foreach (var e in entries)
            {
                float? t = RayHitDistance(e, origin, dir);
                if (t == null) continue;
                if (t.Value < bestT - 1e-5f || (MathF.Abs(t.Value - bestT) <= 1e-5f && bestId != null && string.CompareOrdinal(e.StationId, bestId) < 0))
                {
                    bestT = t.Value;
                    bestId = e.StationId;
                }
            }

            bool found = index.TryRaycastNearest(origin, dir, out var hit);
            Assert.Equal(bestId != null, found);
            if (bestId != null)
            {
                Assert.Equal(bestId, hit.Entry.StationId);
                Assert.InRange(hit.Distance, bestT - 1e-3f, bestT + 1e-3f);
                Assert.All(entries.Where(e => e.StationId != bestId && RayHitDistance(e, origin, dir) is float other),
                    e => Assert.True(RayHitDistance(e, origin, dir)!.Value >= hit.Distance - 2e-3f, $"ray ignored closer station {e.StationId}"));
            }
        }
    }

    // ---------- latency ----------

    [Fact]
    public void Queries_On300StationIndex_AreFast()
    {
        var index = BuildIndex();
        // Warm up JIT.
        index.QueryRadius(new Vector3D<float>(30f, 0f, 30f), 6f);
        index.PointInStation(new Vector3D<float>(30f, 0f, 30f));
        index.TryRaycastNearest(new Vector3D<float>(-10f, 0f, 3f), new Vector3D<float>(1f, 0f, 0f), out _);

        var sw = Stopwatch.StartNew();
        int total = 0;
        for (int i = 0; i < 500; i++)
        {
            float a = i * 0.37f;
            var p = new Vector3D<float>((i % 120) * 1.0f, 0f, (i * 7 % 90) * 1.0f);
            total += index.QueryRadius(p, 5f).Count;
            total += index.QueryRadius(p, 5f, includeClearance: true).Count;
            total += index.PointInStation(p) != null ? 1 : 0;
            total += index.QueryBox(new Vector3D<float>(p.X - 4f, 0f, p.Z - 4f), new Vector3D<float>(p.X + 4f, 0f, p.Z + 4f)).Count;
            var dir = new Vector3D<float>(MathF.Cos(a), 0f, MathF.Sin(a));
            total += index.TryRaycastNearest(p, dir, out _) ? 1 : 0;
            total += index.TryRaycastNearest(p, dir, out _, includeClearance: true) ? 1 : 0;
        }
        sw.Stop();
        _output.WriteLine($"300 stations, 3500 spatial queries: {sw.Elapsed.TotalMilliseconds:F1} ms (hits counted: {total})");
        Assert.True(total > 0);
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(2), $"3500 spatial queries took {sw.Elapsed.TotalMilliseconds:F0} ms");
    }
}
