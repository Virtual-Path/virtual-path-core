using System;
using System.Collections.Generic;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>Level of detail used for rendering a plant station.</summary>
public enum PlantLodLevel
{
    /// <summary>Full equipment mesh (or full placeholder shell for models without a generator).</summary>
    Detailed = 0,

    /// <summary>Single simplified silhouette box in the category colour.</summary>
    Simplified = 1,

    /// <summary>Not drawn (too far away); stations are still selectable through the spatial index.</summary>
    Culled = 2
}

/// <summary>Geometry detail level requested from <see cref="PlantModelMeshResolver"/>.</summary>
public enum EquipmentDetailLevel
{
    /// <summary>Composed equipment mesh built from procedural parts / generated scenes.</summary>
    Detailed = 0,

    /// <summary>Single low-poly silhouette box (used when the station count exceeds the detailed limit).</summary>
    Simplified = 1
}

/// <summary>Tunable thresholds for <see cref="PlantLodPolicy"/>. All distances are in scene metres.</summary>
public sealed record PlantLodSettings
{
    /// <summary>Stations closer than this to the camera are drawn in full detail.</summary>
    public float NearDistance { get; init; } = 18f;

    /// <summary>Stations between <see cref="NearDistance"/> and this distance use the simplified silhouette.</summary>
    public float FarDistance { get; init; } = 45f;

    /// <summary>Above this station count, generation switches to simplified silhouettes automatically.</summary>
    public int DetailedStationLimit { get; init; } = 80;

    /// <summary>Station labels are only relevant for detailed stations within this distance.</summary>
    public float LabelDistance { get; init; } = 30f;

    public static PlantLodSettings Default { get; } = new();
}

/// <summary>Station position (scene metres) used for a camera-distance LOD decision.</summary>
public readonly record struct PlantLodTarget(string StationId, Vector3D<float> Center, float Radius = 0f);

/// <summary>Per-station LOD decision.</summary>
public readonly record struct PlantLodDecision(string StationId, PlantLodLevel Level, float Distance)
{
    /// <summary>True when the station label should be drawn.</summary>
    public bool ShowLabel { get; init; }
}

/// <summary>Aggregated LOD decisions for a frame or camera pose.</summary>
public sealed class PlantLodDecisionSet
{
    private readonly Dictionary<string, PlantLodDecision> _byId = new(StringComparer.Ordinal);

    public IReadOnlyList<PlantLodDecision> Decisions { get; init; } = Array.Empty<PlantLodDecision>();
    public int DetailedCount { get; init; }
    public int SimplifiedCount { get; init; }
    public int CulledCount { get; init; }
    public int LabelCount { get; init; }

    /// <summary>Stations that receive any geometry (detailed + simplified).</summary>
    public int DrawnCount => DetailedCount + SimplifiedCount;

    public bool TryGet(string? stationId, out PlantLodDecision decision)
    {
        if (stationId != null) return _byId.TryGetValue(stationId, out decision);
        decision = default;
        return false;
    }

    internal void Index()
    {
        _byId.Clear();
        foreach (var decision in Decisions)
            _byId[decision.StationId] = decision;
    }
}

/// <summary>
/// Pure, deterministic LOD rules for plant stations:
/// <list type="bullet">
/// <item>camera distance: within <see cref="PlantLodSettings.NearDistance"/> → detailed, within
///   <see cref="PlantLodSettings.FarDistance"/> → simplified silhouette, beyond → culled;</item>
/// <item>station count: a plant with more than <see cref="PlantLodSettings.DetailedStationLimit"/> stations is
///   generated with simplified silhouettes regardless of camera distance (keeps 300-station layouts light);</item>
/// <item>the selected / focused station always stays detailed, and labels are hidden beyond
///   <see cref="PlantLodSettings.LabelDistance"/> or for non-detailed stations.</item>
/// </list>
/// No scene or graphics state is touched, so the decisions can be unit-tested on any machine.
/// </summary>
public static class PlantLodPolicy
{
    public const float DefaultStationRadius = 1.5f;

    /// <summary>Distance from the camera to the station bounding sphere (never negative).</summary>
    public static float DistanceTo(Vector3D<float> cameraPosition, PlantLodTarget target)
    {
        float radius = MathF.Max(0f, target.Radius);
        return MathF.Max(0f, Vector3D.Distance(cameraPosition, target.Center) - radius);
    }

    /// <summary>LOD level for one station given the camera position.</summary>
    public static PlantLodLevel Decide(Vector3D<float> cameraPosition, PlantLodTarget target, PlantLodSettings? settings = null,
        bool isSelected = false, bool isFocused = false)
    {
        if (isSelected || isFocused)
            return PlantLodLevel.Detailed;

        settings ??= PlantLodSettings.Default;
        float near = MathF.Max(0f, settings.NearDistance);
        float far = MathF.Max(near, settings.FarDistance);
        float distance = DistanceTo(cameraPosition, target);
        if (distance <= near) return PlantLodLevel.Detailed;
        if (distance <= far) return PlantLodLevel.Simplified;
        return PlantLodLevel.Culled;
    }

    /// <summary>Generation-time detail level: large plants use simplified silhouettes for every station.</summary>
    public static EquipmentDetailLevel DecideDetailLevel(int stationCount, PlantLodSettings? settings = null)
    {
        settings ??= PlantLodSettings.Default;
        int limit = Math.Max(1, settings.DetailedStationLimit);
        return stationCount > limit ? EquipmentDetailLevel.Simplified : EquipmentDetailLevel.Detailed;
    }

    /// <summary>Station labels are only drawn for detailed stations within the label distance.</summary>
    public static bool ShowLabel(PlantLodLevel level, float distance, PlantLodSettings? settings = null)
    {
        settings ??= PlantLodSettings.Default;
        return level == PlantLodLevel.Detailed && distance <= MathF.Max(0f, settings.LabelDistance);
    }

    /// <summary>Evaluate every target for a camera pose and aggregate the counts (deterministic order).</summary>
    public static PlantLodDecisionSet DecideAll(Vector3D<float> cameraPosition, IEnumerable<PlantLodTarget> targets,
        PlantLodSettings? settings = null, string? selectedStationId = null, string? focusedStationId = null)
    {
        ArgumentNullException.ThrowIfNull(targets);
        settings ??= PlantLodSettings.Default;

        var decisions = new List<PlantLodDecision>();
        int detailed = 0, simplified = 0, culled = 0, labels = 0;
        foreach (var target in targets)
        {
            bool selected = selectedStationId != null && string.Equals(selectedStationId, target.StationId, StringComparison.Ordinal);
            bool focused = focusedStationId != null && string.Equals(focusedStationId, target.StationId, StringComparison.Ordinal);
            var level = Decide(cameraPosition, target, settings, selected, focused);
            float distance = DistanceTo(cameraPosition, target);
            bool label = ShowLabel(level, distance, settings);
            switch (level)
            {
                case PlantLodLevel.Detailed: detailed++; break;
                case PlantLodLevel.Simplified: simplified++; break;
                default: culled++; break;
            }
            if (label) labels++;
            decisions.Add(new PlantLodDecision(target.StationId, level, distance) { ShowLabel = label });
        }

        var set = new PlantLodDecisionSet
        {
            Decisions = decisions,
            DetailedCount = detailed,
            SimplifiedCount = simplified,
            CulledCount = culled,
            LabelCount = labels
        };
        set.Index();
        return set;
    }

    /// <summary>Build LOD targets from a spatial index (footprint centres, bounding radius over XZ).</summary>
    public static IReadOnlyList<PlantLodTarget> TargetsFrom(PlantSpatialIndex? index)
    {
        if (index == null || index.Count == 0)
            return Array.Empty<PlantLodTarget>();
        var targets = new List<PlantLodTarget>(index.Count);
        foreach (var entry in index.Entries)
        {
            float radius = MathF.Sqrt(entry.HalfWidth * entry.HalfWidth + entry.HalfDepth * entry.HalfDepth);
            targets.Add(new PlantLodTarget(entry.StationId, new Vector3D<float>(entry.Center.X, entry.BaseY + entry.Height * 0.5f, entry.Center.Z), radius));
        }
        return targets;
    }
}
