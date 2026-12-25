using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlantLodPolicyTests
{
    private static readonly Vector3D<float> Camera = new(0f, 8f, 0f);

    [Theory]
    [InlineData(0f, PlantLodLevel.Detailed)]      // at the camera
    [InlineData(17.9f, PlantLodLevel.Detailed)]   // inside NearDistance (18)
    [InlineData(18f, PlantLodLevel.Detailed)]     // boundary is inclusive
    [InlineData(18.1f, PlantLodLevel.Simplified)]
    [InlineData(30f, PlantLodLevel.Simplified)]
    [InlineData(45f, PlantLodLevel.Simplified)]   // boundary is inclusive
    [InlineData(45.1f, PlantLodLevel.Culled)]
    [InlineData(400f, PlantLodLevel.Culled)]
    public void Decide_UsesCameraDistanceThresholds(float distance, PlantLodLevel expected)
    {
        var target = new PlantLodTarget("st", Camera + new Vector3D<float>(0f, 0f, distance));
        Assert.Equal(expected, PlantLodPolicy.Decide(Camera, target));
        Assert.Equal(expected, PlantLodPolicy.Decide(Camera, target, PlantLodSettings.Default, isSelected: false, isFocused: false));
    }

    [Fact]
    public void Decide_SelectedOrFocusedStation_AlwaysStaysDetailed_EvenWhenFar()
    {
        var far = new PlantLodTarget("st_far", Camera + new Vector3D<float>(0f, 0f, 500f), 2f);
        Assert.Equal(PlantLodLevel.Culled, PlantLodPolicy.Decide(Camera, far));
        Assert.Equal(PlantLodLevel.Detailed, PlantLodPolicy.Decide(Camera, far, isSelected: true));
        Assert.Equal(PlantLodLevel.Detailed, PlantLodPolicy.Decide(Camera, far, isFocused: true));
    }

    [Fact]
    public void Decide_SubtractsBoundingRadius_AndCustomSettingsApply()
    {
        // Centre is 60 m away but the station radius is 20 m → effective distance 40 m → simplified by default.
        var target = new PlantLodTarget("st", new Vector3D<float>(60f, 0f, 0f), 20f);
        Assert.Equal(40f, PlantLodPolicy.DistanceTo(Vector3D<float>.Zero, target), 3);
        Assert.Equal(PlantLodLevel.Simplified, PlantLodPolicy.Decide(Vector3D<float>.Zero, target));

        var tight = new PlantLodSettings { NearDistance = 5f, FarDistance = 10f };
        Assert.Equal(PlantLodLevel.Culled, PlantLodPolicy.Decide(Vector3D<float>.Zero, target, tight));
        // Radius larger than distance never yields a negative distance.
        Assert.Equal(0f, PlantLodPolicy.DistanceTo(Vector3D<float>.Zero, new PlantLodTarget("x", Vector3D<float>.Zero, 10f)), 3);

        // Inverted distances are tolerated (far clamps to near).
        var inverted = new PlantLodSettings { NearDistance = 20f, FarDistance = 5f };
        Assert.Equal(PlantLodLevel.Detailed, PlantLodPolicy.Decide(Vector3D<float>.Zero, new PlantLodTarget("a", new Vector3D<float>(15f, 0, 0))));
        Assert.Equal(PlantLodLevel.Detailed, PlantLodPolicy.Decide(Vector3D<float>.Zero, new PlantLodTarget("a", new Vector3D<float>(15f, 0, 0)), inverted));
        Assert.Equal(PlantLodLevel.Culled, PlantLodPolicy.Decide(Vector3D<float>.Zero, new PlantLodTarget("a", new Vector3D<float>(25f, 0, 0)), inverted));
    }

    [Fact]
    public void DecideDetailLevel_SwitchesToSimplifiedAboveStationLimit()
    {
        Assert.Equal(EquipmentDetailLevel.Detailed, PlantLodPolicy.DecideDetailLevel(0));
        Assert.Equal(EquipmentDetailLevel.Detailed, PlantLodPolicy.DecideDetailLevel(1));
        Assert.Equal(EquipmentDetailLevel.Detailed, PlantLodPolicy.DecideDetailLevel(80));
        Assert.Equal(EquipmentDetailLevel.Simplified, PlantLodPolicy.DecideDetailLevel(81));
        Assert.Equal(EquipmentDetailLevel.Simplified, PlantLodPolicy.DecideDetailLevel(300));

        var custom = new PlantLodSettings { DetailedStationLimit = 300 };
        Assert.Equal(EquipmentDetailLevel.Detailed, PlantLodPolicy.DecideDetailLevel(300, custom));
        Assert.Equal(EquipmentDetailLevel.Simplified, PlantLodPolicy.DecideDetailLevel(301, custom));
        // Degenerate limits are clamped to at least one station.
        Assert.Equal(EquipmentDetailLevel.Simplified, PlantLodPolicy.DecideDetailLevel(2, new PlantLodSettings { DetailedStationLimit = 0 }));
    }

    [Fact]
    public void ShowLabel_OnlyForDetailedStationsWithinLabelDistance()
    {
        Assert.True(PlantLodPolicy.ShowLabel(PlantLodLevel.Detailed, 10f));
        Assert.True(PlantLodPolicy.ShowLabel(PlantLodLevel.Detailed, 30f));
        Assert.False(PlantLodPolicy.ShowLabel(PlantLodLevel.Detailed, 30.1f));
        Assert.False(PlantLodPolicy.ShowLabel(PlantLodLevel.Simplified, 5f));
        Assert.False(PlantLodPolicy.ShowLabel(PlantLodLevel.Culled, 1f));
        Assert.False(PlantLodPolicy.ShowLabel(PlantLodLevel.Detailed, 12f, new PlantLodSettings { LabelDistance = 10f }));
    }

    [Fact]
    public void DecideAll_300Stations_HalfNearHalfMid_CountsDetailedAndSimplified()
    {
        // 300 stations: 150 close (distance 5 m → detailed) and 150 at 25 m (→ simplified silhouette).
        var targets = new List<PlantLodTarget>();
        for (int i = 0; i < 300; i++)
        {
            float distance = i < 150 ? 5f : 25f;
            targets.Add(new PlantLodTarget($"st_{i:000}", Camera + new Vector3D<float>(0f, 0f, distance)));
        }

        var set = PlantLodPolicy.DecideAll(Camera, targets);

        Assert.Equal(300, set.Decisions.Count);
        Assert.Equal(150, set.DetailedCount);
        Assert.Equal(150, set.SimplifiedCount);
        Assert.Equal(0, set.CulledCount);
        Assert.Equal(300, set.DrawnCount);
        // Detailed stations are at 5 m (label shown → 150); simplified stations never show labels.
        Assert.Equal(150, set.LabelCount);
        Assert.True(set.TryGet("st_000", out var near));
        Assert.Equal(PlantLodLevel.Detailed, near.Level);
        Assert.Equal(5f, near.Distance, 3);
        Assert.True(near.ShowLabel);
        Assert.True(set.TryGet("st_299", out var mid));
        Assert.Equal(PlantLodLevel.Simplified, mid.Level);
        Assert.Equal(25f, mid.Distance, 3);
        Assert.False(mid.ShowLabel);
        // Labels are hidden beyond the label distance even for detailed stations (LabelDistance = 10 → only the 5 m half).
        var midDetailed = PlantLodPolicy.DecideAll(Camera, targets, new PlantLodSettings { NearDistance = 30f, FarDistance = 45f, LabelDistance = 10f });
        Assert.Equal(300, midDetailed.DetailedCount);
        Assert.Equal(150, midDetailed.LabelCount);
        Assert.Equal(0, midDetailed.CulledCount);
    }

    [Fact]
    public void DecideAll_MixedNearMidFar_CountsAllLevels_AndSelectionOverridesCulling()
    {
        var targets = new List<PlantLodTarget>();
        for (int i = 0; i < 300; i++)
        {
            float d = i % 3 == 0 ? 4f : i % 3 == 1 ? 26f : 120f;
            targets.Add(new PlantLodTarget($"st_{i:000}", new Vector3D<float>(0f, 0f, d)));
        }

        var set = PlantLodPolicy.DecideAll(Vector3D<float>.Zero, targets);
        Assert.Equal(100, set.DetailedCount);
        Assert.Equal(100, set.SimplifiedCount);
        Assert.Equal(100, set.CulledCount);
        Assert.Equal(100, set.LabelCount);

        // Selecting a far station promotes it to detailed; focusing another does the same.
        var selected = PlantLodPolicy.DecideAll(Vector3D<float>.Zero, targets, selectedStationId: "st_002");
        Assert.Equal(101, selected.DetailedCount);
        Assert.Equal(99, selected.CulledCount);
        Assert.Equal(PlantLodLevel.Detailed, selected.Decisions.Single(d => d.StationId == "st_002").Level);

        var focused = PlantLodPolicy.DecideAll(Vector3D<float>.Zero, targets, focusedStationId: "st_011");
        Assert.Equal(101, focused.DetailedCount);
        Assert.Equal(100, focused.SimplifiedCount);
        Assert.Equal(99, focused.CulledCount);
        Assert.Equal(PlantLodLevel.Detailed, focused.Decisions.Single(d => d.StationId == "st_011").Level);

        // Deterministic: same inputs → same decisions.
        var again = PlantLodPolicy.DecideAll(Vector3D<float>.Zero, targets);
        Assert.Equal(set.Decisions, again.Decisions);
        Assert.False(set.TryGet("missing", out _));
        Assert.False(set.TryGet(null, out _));
    }

    [Fact]
    public void TargetsFrom_SpatialIndex_BuildsPerStationTargetsWithBoundingRadius()
    {
        var plant = PlantLayout.Create("Lod", "plant_lod");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        var library = EquipmentLibrary.LoadDefault();
        for (int i = 0; i < 6; i++)
        {
            var station = plant.AddStation(line.Id, "eq.conveyor.belt@1.0.0", $"Belt {i}", $"st_{i}");
            station.Transform = StationTransform.At(i * 6000f, 0f, 0f, rotY: 90f);
            station.Footprint = StationFootprint.Create(3000f, 900f, 600f);
        }

        var index = PlantSpatialIndex.FromPlant(plant, library);
        var targets = PlantLodPolicy.TargetsFrom(index);
        Assert.Equal(6, targets.Count);
        Assert.All(targets, t =>
        {
            Assert.StartsWith("st_", t.StationId);
            Assert.InRange(t.Radius, 1.4f, 1.6f); // half extents 1.5 × 0.45 → radius 1.566
        });
        Assert.Empty(PlantLodPolicy.TargetsFrom(null));
        Assert.Empty(PlantLodPolicy.TargetsFrom(new PlantSpatialIndex(new List<PlantSpatialEntry>())));
    }
}
