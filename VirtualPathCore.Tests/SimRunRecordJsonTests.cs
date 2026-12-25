using System;
using System.IO;
using System.Linq;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class SimRunRecordJsonTests
{
    [Fact]
    public void Load_RealisticMachiningFixture_ReadsAllSimRunRecordFields()
    {
        var run = PlaybackTestData.LoadMachiningRun();

        Assert.Equal("run_a1b2c3d4e5f60718", run.RunId);
        Assert.Equal("scn_machining_cell", run.ScenarioId);
        Assert.Equal("COMPLETED", run.Status);
        Assert.True(run.IsCompleted);
        Assert.Equal("2026-12-25T08:15:30.123Z", run.CreatedAt);
        Assert.Equal("standard", run.Detail);
        Assert.Equal(new[] { 101, 102 }, run.Seeds.ToArray());
        Assert.Equal(101, run.PrimarySeed);

        Assert.Equal(2, run.Kpis.Count);
        var kpi = run.Kpis[0];
        Assert.Equal("scn_machining_cell", kpi.ScenarioId);
        Assert.Equal(101, kpi.Seed);
        Assert.Equal("standard", kpi.Detail);
        Assert.Equal(28800, kpi.HorizonSec);
        Assert.Equal(3600, kpi.WarmupSec);
        Assert.Equal(396, kpi.ThroughputUnits);
        Assert.Equal(1234.5, kpi.LeadTimeAvgSec, 9);
        Assert.Equal(2410.0, kpi.LeadTimeP95Sec, 9);
        Assert.Equal(2, kpi.OrdersOnTime);
        Assert.Equal(3, kpi.OrdersCompleted);
        Assert.Equal(18, kpi.ScrapUnits);
        Assert.Equal(8422, kpi.EventCount);
        Assert.Empty(kpi.Warnings);
        Assert.Equal(4, kpi.Stations.Count);

        var st20 = kpi.Stations.Single(s => s.StationId == "st_20");
        Assert.Equal(27000, st20.AvailableSec);
        Assert.Equal(18900, st20.ProcessingSec);
        Assert.Equal(1350, st20.SetupSec);
        Assert.Equal(0.75, st20.Utilization, 9);
        Assert.Equal(0.7, st20.ProcessingFraction, 9);
        Assert.Equal(0.05, st20.SetupFraction, 9);
        Assert.Equal(405, st20.CompletedUnits);
        Assert.Equal(9, st20.ScrapUnits);
        Assert.Equal(0.684782609, st20.Oee, 9);

        // Bottleneck ranking: utilization descending, station id ascending.
        Assert.Equal(new[] { "st_20", "st_10", "st_30", "st_40" }, kpi.Bottlenecks.Select(b => b.StationId).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4 }, kpi.Bottlenecks.Select(b => b.Rank).ToArray());
        Assert.Equal(0.75, kpi.Bottlenecks[0].Utilization, 9);

        var aggregate = run.Aggregate;
        Assert.NotNull(aggregate);
        Assert.Equal(2, aggregate!.SeedCount);
        Assert.Equal(399.0, aggregate.ThroughputUnits, 9);
        Assert.Equal(0.50949074, aggregate.AverageUtilization, 9);
        Assert.Equal(0.755, aggregate.MaximumUtilization, 9);
        Assert.Equal(4, aggregate.Stations.Count);
        var aggSt20 = aggregate.Stations.Single(s => s.StationId == "st_20");
        Assert.Equal(0.755, aggSt20.Utilization, 9);
        Assert.Equal(408.0, aggSt20.CompletedUnits, 9); // mean of 405 and 411
        Assert.Equal(0.063333334, aggSt20.DownFraction, 9); // mean of 1800/27000 and 1620/27000
        Assert.Equal(0.68977471, aggSt20.Oee, 9);
        Assert.Empty(aggregate.Warnings);

        Assert.Equal(2, run.EventLogRefs.Count);
        Assert.Equal(101, run.EventLogRefs[0].Seed);
        Assert.Equal(8422, run.EventLogRefs[0].Events);
        Assert.Equal("events-101.ndjson", run.EventLogRefs[0].File);
        Assert.Equal("/api/v1/sim-runs/run_a1b2c3d4e5f60718/events?seed=101", run.EventLogRefs[0].Href);
        Assert.Equal("events-102.ndjson", run.EventLogRefs[1].File);
    }

    [Fact]
    public void AggregateStationLookup_AndHelpers_Work()
    {
        var run = PlaybackTestData.LoadMachiningRun();

        var station = run.FindAggregateStation("st_30");
        Assert.NotNull(station);
        Assert.Equal(0.438888888, station!.Utilization, 9);
        Assert.Null(run.FindAggregateStation("st_unknown"));
        Assert.Null(run.FindAggregateStation(null));
        Assert.Equal(4, run.AggregateStations.Count);
        Assert.Equal(102, run.FindKpi(102)!.Seed);
        Assert.Equal(101, run.FindKpi(999)!.Seed); // falls back to the first seed KPI
    }

    [Fact]
    public void GetBottlenecks_UsesPerSeedRanking_ThenFallsBackToAggregateRanking()
    {
        var run = PlaybackTestData.LoadMachiningRun();

        var seed101 = run.GetBottlenecks(101);
        var seed102 = run.GetBottlenecks(102);
        Assert.Equal("st_20", seed101[0].StationId);
        Assert.Equal(1, seed101[0].Rank);
        Assert.Equal("st_20", seed102[0].StationId);
        Assert.Equal(4, seed102.Count);

        // Without per-seed KPIs the ranking is derived from aggregate stations (utilization desc, id asc).
        var aggregateOnly = run with { Kpis = new() };
        var derived = aggregateOnly.GetBottlenecks(101);
        Assert.Equal(new[] { "st_20", "st_10", "st_30", "st_40" }, derived.Select(b => b.StationId).ToArray());
        Assert.Equal(new[] { 1, 2, 3, 4 }, derived.Select(b => b.Rank).ToArray());
        Assert.Equal(0.755, derived[0].Utilization, 9);
        Assert.Equal(0.438888888, derived[2].Utilization, 9);

        // Ties break by station id ascending.
        var tied = new SimRunRecord
        {
            Aggregate = new KpiAggregate
            {
                Stations = new()
                {
                    new StationAggregate { StationId = "st_b", Utilization = 0.5 },
                    new StationAggregate { StationId = "st_a", Utilization = 0.5 }
                }
            }
        };
        Assert.Equal(new[] { "st_a", "st_b" }, tied.GetBottlenecks().Select(b => b.StationId).ToArray());

        // No KPI data at all: empty ranking, never null.
        Assert.Empty(new SimRunRecord().GetBottlenecks());
    }

    [Fact]
    public void Parse_ToleratesUnknownPropertiesAndMissingOptionals()
    {
        const string json = """
        {
          "runId": "run_0011223344556677",
          "scenarioId": "scn_x",
          "status": "COMPLETED",
          "futureTopLevelField": { "nested": [1, 2, 3] },
          "seeds": [7],
          "aggregate": { "seedCount": 1, "throughputUnits": 12.5, "futureAggregateField": true }
        }
        """;

        var run = SimRunRecordJson.Parse(json);

        Assert.Equal("run_0011223344556677", run.RunId);
        Assert.Equal("scn_x", run.ScenarioId);
        Assert.Null(run.Detail);
        Assert.Null(run.CreatedAt is { Length: > 0 } ? run.CreatedAt : null);
        Assert.Equal(new[] { 7 }, run.Seeds.ToArray());
        Assert.Empty(run.Kpis);
        Assert.Empty(run.EventLogRefs);
        Assert.Equal(12.5, run.Aggregate!.ThroughputUnits, 9);
        Assert.Empty(run.Aggregate.Stations);
    }

    [Fact]
    public void Serialize_RoundTripsTheFixture()
    {
        var run = PlaybackTestData.LoadMachiningRun();
        string json = SimRunRecordJson.Serialize(run);
        var again = SimRunRecordJson.Parse(json);

        Assert.Equal(run.RunId, again.RunId);
        Assert.Equal(run.Seeds, again.Seeds);
        Assert.Equal(run.Kpis.Count, again.Kpis.Count);
        Assert.Equal(run.Aggregate!.Stations.Count, again.Aggregate!.Stations.Count);
        Assert.Equal(run.Aggregate.Stations[1].Oee, again.Aggregate.Stations[1].Oee, 9);
        Assert.Equal(run.Kpis[1].Bottlenecks[0].StationId, again.Kpis[1].Bottlenecks[0].StationId);
        Assert.Equal(run.EventLogRefs[1].Href, again.EventLogRefs[1].Href);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{not json")]
    [InlineData("null")]
    public void Parse_InvalidInput_ThrowsInvalidDataException(string json)
    {
        Assert.Throws<InvalidDataException>(() => SimRunRecordJson.Parse(json));
    }

    [Fact]
    public void Load_MissingFile_ThrowsFileNotFoundException()
    {
        Assert.Throws<FileNotFoundException>(() => SimRunRecordJson.Load(Path.Combine(AppContext.BaseDirectory, "contracts", "missing-run.json")));
    }
}
