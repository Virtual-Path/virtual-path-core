using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtualPathCore.Models.Playback;

/// <summary>
/// Persisted record of one simulation run, mirroring <c>virtual-path-sim</c>'s
/// <c>com.virtualpath.sim.run.SimRunRecord</c> JSON (<c>run.json</c> / <c>GET /api/v1/sim-runs/{runId}</c>).
/// </summary>
public sealed record SimRunRecord
{
    public const string StatusCompleted = "COMPLETED";

    public string RunId { get; init; } = "";
    public string ScenarioId { get; init; } = "";
    public string Status { get; init; } = "";
    public string CreatedAt { get; init; } = "";
    public string? Detail { get; init; }
    public List<int> Seeds { get; init; } = new();
    public List<SimKpi> Kpis { get; init; } = new();
    public KpiAggregate? Aggregate { get; init; }
    public List<EventLogRef> EventLogRefs { get; init; } = new();

    public bool IsCompleted => string.Equals(Status, StatusCompleted, StringComparison.OrdinalIgnoreCase);

    /// <summary>First seed of the run (the seed served by <c>GET /events</c> when <c>seed</c> is omitted), or 0.</summary>
    public int PrimarySeed => Seeds is { Count: > 0 } ? Seeds[0] : 0;

    /// <summary>Per-seed KPI block for <paramref name="seed"/>, or null when the seed (or per-seed KPIs) is absent.</summary>
    public SimKpi? FindKpi(int seed)
        => Kpis?.FirstOrDefault(k => k != null && k.Seed == seed) ?? Kpis?.FirstOrDefault();

    /// <summary>
    /// Bottleneck ranking used for the playback highlight: the per-seed ranking of the requested seed
    /// when present, otherwise the aggregate stations ranked by utilization descending and station id
    /// ascending (the same criterion <c>virtual-path-sim</c>'s <c>DesKernel</c> uses). Never null.
    /// </summary>
    public IReadOnlyList<BottleneckRank> GetBottlenecks(int? seed = null)
    {
        var kpi = seed.HasValue ? Kpis?.FirstOrDefault(k => k != null && k.Seed == seed.Value) : null;
        kpi ??= Kpis?.FirstOrDefault();
        if (kpi?.Bottlenecks is { Count: > 0 } ranked)
            return ranked;

        var stations = Aggregate?.Stations;
        if (stations == null || stations.Count == 0)
            return Array.Empty<BottleneckRank>();
        var ordered = stations
            .Where(s => s != null && !string.IsNullOrEmpty(s.StationId))
            .OrderByDescending(s => s.Utilization)
            .ThenBy(s => s.StationId, StringComparer.Ordinal)
            .ToList();
        var result = new List<BottleneckRank>(ordered.Count);
        for (int i = 0; i < ordered.Count; i++)
        {
            var station = ordered[i];
            result.Add(new BottleneckRank
            {
                Rank = i + 1,
                StationId = station.StationId,
                Utilization = station.Utilization,
                BlockedFraction = station.BlockedFraction,
                StarvedFraction = station.StarvedFraction
            });
        }
        return result;
    }

    /// <summary>Aggregate station KPIs (arithmetic mean across seeds), or an empty list.</summary>
    public IReadOnlyList<StationAggregate> AggregateStations => Aggregate?.Stations ?? (IReadOnlyList<StationAggregate>)Array.Empty<StationAggregate>();

    /// <summary>Find the aggregate KPI row of a station, or null when the run record has no aggregate data for it.</summary>
    public StationAggregate? FindAggregateStation(string? stationId)
        => string.IsNullOrEmpty(stationId) || Aggregate?.Stations == null
            ? null
            : Aggregate.Stations.FirstOrDefault(s => s != null && string.Equals(s.StationId, stationId, StringComparison.Ordinal));
}

/// <summary>Reference to the NDJSON event log of one seed of a run (<c>EventLogRef</c>).</summary>
public sealed record EventLogRef
{
    public int Seed { get; init; }
    public int Events { get; init; }
    public string File { get; init; } = "";
    public string Href { get; init; } = "";
}

/// <summary>Scalar KPIs of one replication (<c>SimKpi</c>).</summary>
public sealed record SimKpi
{
    public string ScenarioId { get; init; } = "";
    public int Seed { get; init; }
    public string? Detail { get; init; }
    public double HorizonSec { get; init; }
    public double WarmupSec { get; init; }
    public int ThroughputUnits { get; init; }
    public double LeadTimeAvgSec { get; init; }
    public double LeadTimeP95Sec { get; init; }
    public double OnTimeRate { get; init; }
    public int OrdersCompleted { get; init; }
    public int OrdersOnTime { get; init; }
    public int ScrapUnits { get; init; }
    public double AverageUtilization { get; init; }
    public double MaximumUtilization { get; init; }
    public List<StationKpi> Stations { get; init; } = new();
    public List<BottleneckRank> Bottlenecks { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
    public int EventCount { get; init; }
}

/// <summary>Per-station KPI of one replication (<c>StationKpi</c>).</summary>
public sealed record StationKpi
{
    public string StationId { get; init; } = "";
    public double AvailableSec { get; init; }
    public double ProcessingSec { get; init; }
    public double SetupSec { get; init; }
    public double BlockedSec { get; init; }
    public double StarvedSec { get; init; }
    public double DownSec { get; init; }
    public double IdleSec { get; init; }
    public double Utilization { get; init; }
    public double ProcessingFraction { get; init; }
    public double SetupFraction { get; init; }
    public double BlockedFraction { get; init; }
    public double StarvedFraction { get; init; }
    public double DownFraction { get; init; }
    public double IdleFraction { get; init; }
    public double CompletedUnits { get; init; }
    public double ScrapUnits { get; init; }
    public double Availability { get; init; }
    public double Performance { get; init; }
    public double Quality { get; init; }
    public double Oee { get; init; }
}

/// <summary>One entry of the deterministic bottleneck ranking (<c>BottleneckRank</c>).</summary>
public sealed record BottleneckRank
{
    public int Rank { get; init; }
    public string StationId { get; init; } = "";
    public double Utilization { get; init; }
    public double BlockedFraction { get; init; }
    public double StarvedFraction { get; init; }
}

/// <summary>Arithmetic mean of the per-seed KPIs of a run (<c>KpiAggregate</c>).</summary>
public sealed record KpiAggregate
{
    public int SeedCount { get; init; }
    public double ThroughputUnits { get; init; }
    public double LeadTimeAvgSec { get; init; }
    public double LeadTimeP95Sec { get; init; }
    public double OnTimeRate { get; init; }
    public double OrdersCompleted { get; init; }
    public double OrdersOnTime { get; init; }
    public double ScrapUnits { get; init; }
    public double AverageUtilization { get; init; }
    public double MaximumUtilization { get; init; }
    public List<StationAggregate> Stations { get; init; } = new();
    public List<string> Warnings { get; init; } = new();
}

/// <summary>Per-station mean KPIs across the seeds of a run (<c>StationAggregate</c>).</summary>
public sealed record StationAggregate
{
    public string StationId { get; init; } = "";
    public double AvailableSec { get; init; }
    public double ProcessingSec { get; init; }
    public double SetupSec { get; init; }
    public double BlockedSec { get; init; }
    public double StarvedSec { get; init; }
    public double DownSec { get; init; }
    public double IdleSec { get; init; }
    public double Utilization { get; init; }
    public double ProcessingFraction { get; init; }
    public double SetupFraction { get; init; }
    public double BlockedFraction { get; init; }
    public double StarvedFraction { get; init; }
    public double DownFraction { get; init; }
    public double IdleFraction { get; init; }
    public double CompletedUnits { get; init; }
    public double ScrapUnits { get; init; }
    public double Availability { get; init; }
    public double Performance { get; init; }
    public double Quality { get; init; }
    public double Oee { get; init; }
}
