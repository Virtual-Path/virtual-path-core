using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Silk.NET.Maths;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class PlaybackViewModelTests
{
    private const string SmallEvents =
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":0,\"type\":\"job.arrive\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":0,\"type\":\"job.start\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":4,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"blocked\"}\n" +
        "{\"t\":6,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":10,\"type\":\"job.finish\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":10,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"idle\"}\n" +
        "{\"t\":10,\"type\":\"order.done\",\"entityId\":\"wo_1\",\"entityType\":\"order\",\"orderId\":\"wo_1\",\"data\":{\"produced\":1,\"scrap\":0}}\n";

    private sealed class ManualPlaybackClock : IPlaybackClock
    {
        public bool IsRunning { get; private set; }
        public Action<TimeSpan>? OnTick { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public void Start(Action<TimeSpan> onTick)
        {
            OnTick = onTick;
            IsRunning = true;
            StartCount++;
        }

        public void Stop()
        {
            OnTick = null;
            IsRunning = false;
            StopCount++;
        }

        public void Tick(TimeSpan elapsed)
        {
            if (IsRunning) OnTick?.Invoke(elapsed);
        }

        public void TickSeconds(double seconds) => Tick(TimeSpan.FromSeconds(seconds));
    }

    private sealed class FakeRunClient : ISimRunClient
    {
        public SimRunRecord Record { get; set; } = SmallRecord();
        public string EventsText { get; set; } = SmallEvents;
        public Exception? Failure { get; set; }
        public List<string> Calls { get; } = new();
        public string? RunBaseUrl, EventsBaseUrl, RequestedRunId;
        public int? RequestedSeed;
        public double? RequestedHorizon;

        public Task<SimRunRecord> GetRunAsync(string baseUrl, string runId, CancellationToken cancellationToken = default)
        {
            Calls.Add($"run:{baseUrl}:{runId}");
            RunBaseUrl = baseUrl;
            if (Failure != null) return Task.FromException<SimRunRecord>(Failure);
            return Task.FromResult(Record);
        }

        public Task<PlaybackEventLog> GetEventsAsync(string baseUrl, string runId, int? seed, double? horizon = null,
            IProgress<int>? progress = null, CancellationToken cancellationToken = default)
        {
            Calls.Add($"events:{baseUrl}:{runId}:{seed}");
            EventsBaseUrl = baseUrl;
            RequestedRunId = runId;
            RequestedSeed = seed;
            RequestedHorizon = horizon;
            if (Failure != null) return Task.FromException<PlaybackEventLog>(Failure);
            progress?.Report(4);
            return Task.FromResult(PlaybackEventLog.LoadText(EventsText, horizon));
        }

        public Task<ScenarioV1> GetScenarioAsync(string baseUrl, string scenarioId, CancellationToken cancellationToken = default)
            => throw new NotSupportedException();
    }

    private static SimRunRecord SmallRecord()
    {
        var run = PlaybackTestData.LoadMachiningRun();
        var kpi = run.Kpis[0] with { HorizonSec = 60 };
        return run with { Kpis = new List<SimKpi> { kpi, run.Kpis[1] } };
    }

    private static (PlaybackViewModel Vm, FakeRunClient Client, ManualPlaybackClock Clock) CreateVm(Func<PlaybackLayout>? layout = null)
    {
        var client = new FakeRunClient();
        var clock = new ManualPlaybackClock();
        var vm = new PlaybackViewModel(client, clock, layout ?? PlaybackTestData.Layout4);
        return (vm, client, clock);
    }

    [Fact]
    public void InitialState_HasSensibleDefaults()
    {
        var (vm, _, _) = CreateVm();

        Assert.Equal("http://localhost:8090", vm.ServerUrl);
        Assert.Equal("", vm.RunId);
        Assert.Equal("", vm.SeedText);
        Assert.Equal(new[] { 1, 2, 5, 10, 30, 60 }, vm.SpeedOptions.Select(o => o.Speed).ToArray());
        Assert.Equal(new[] { "1×", "2×", "5×", "10×", "30×", "60×" }, vm.SpeedOptions.Select(o => o.Label).ToArray());
        Assert.Equal(1, vm.SelectedSpeed);
        Assert.Same(vm.SpeedOptions[0], vm.SelectedSpeedOption);
        Assert.True(vm.ShowBottlenecks);
        Assert.False(vm.HasEvents);
        Assert.False(vm.CanPlay);
        Assert.False(vm.CanPause);
        Assert.False(vm.HasError);
        Assert.False(vm.HasStatus);
        Assert.False(vm.HasRun);
        Assert.False(vm.IsLoading);
        Assert.True(vm.CanLoad);
        Assert.False(vm.IsPlaying);
        Assert.Equal("00:00 / 00:00", vm.TimeText);
        Assert.Equal(0.0, vm.Duration);
        Assert.Equal(0.0, vm.MaxScrubTime);
        Assert.Empty(vm.BottleneckStationIds);
        Assert.Equal("", vm.PrimaryBottleneckId);
        Assert.False(vm.HasSelectedStation);
        Assert.Null(vm.CurrentFrame);
        Assert.Null(vm.Run);
        Assert.Equal(new[] { "Idle", "Setup", "Processing", "Blocked", "Starved", "Down" }, vm.LegendItems.Select(l => l.Label).ToArray());
        Assert.All(vm.LegendItems, item =>
        {
            Assert.StartsWith("#", item.ColorHex);
            Assert.NotNull(item.Swatch);
        });
    }

    [Fact]
    public async Task LoadFromServer_FetchesRunThenEvents_UsesFirstSeedAndKpiHorizon()
    {
        var (vm, client, _) = CreateVm();
        int frameEvents = 0, stateEvents = 0;
        vm.FrameChanged += _ => frameEvents++;
        vm.StateChanged += () => stateEvents++;

        vm.ServerUrl = "http://sim.local:8090/";
        vm.RunId = "run_a1b2c3d4e5f60718";
        bool ok = await vm.LoadFromServerAsync();

        Assert.True(ok);
        Assert.Equal(new[]
        {
            "run:http://sim.local:8090/:run_a1b2c3d4e5f60718",
            "events:http://sim.local:8090/:run_a1b2c3d4e5f60718:101"
        }, client.Calls.ToArray());
        Assert.Equal(101, client.RequestedSeed);
        Assert.Equal(60.0, client.RequestedHorizon);
        Assert.False(vm.IsLoading);
        Assert.Equal("", vm.ErrorText);
        Assert.True(vm.HasStatus);
        Assert.Contains("8 events", vm.StatusText);
        Assert.Contains("run_a1b2c3d4e5f60718", vm.StatusText);
        Assert.Contains("seed 101", vm.StatusText);

        Assert.NotNull(vm.Run);
        Assert.True(vm.HasRun);
        Assert.NotNull(vm.Log);
        Assert.Equal(8, vm.Log!.EventCount);
        Assert.True(vm.HasEvents);
        Assert.Equal(60.0, vm.Duration, 9);
        Assert.Equal(60.0, vm.MaxScrubTime, 9);
        Assert.Equal(60.0, vm.Engine!.Duration, 9);
        Assert.Equal("00:00 / 01:00", vm.TimeText);
        Assert.Equal(0.0, vm.CurrentTime, 9);
        Assert.Equal(0, vm.CompletedUnits);
        Assert.Equal(0, vm.CompletedOrders);
        Assert.True(vm.CanPlay);
        Assert.False(vm.CanPause);
        Assert.Equal(4, vm.Layout.Stations.Count);

        // Run summary + bottleneck derived from the run record (seed 101 ranking → st_20).
        Assert.Contains("run_a1b2c3d4e5f60718", vm.RunSummaryText);
        Assert.Contains("scn_machining_cell", vm.RunSummaryText);
        Assert.Contains("2 seed(s)", vm.RunSummaryText);
        Assert.Contains("399", vm.RunSummaryText);
        Assert.Contains("50.9%", vm.RunSummaryText);
        Assert.Equal("st_20", vm.PrimaryBottleneckId);
        Assert.Equal(new[] { "st_20" }, vm.BottleneckStationIds.ToArray());
        Assert.True(frameEvents >= 1);
        Assert.True(stateEvents >= 1);
        Assert.NotNull(vm.CurrentFrame);
        Assert.Equal(PlaybackMachineState.Processing, vm.CurrentFrame!.StateOf("st_10"));
    }

    [Fact]
    public async Task LoadFromServer_ExplicitSeed_AndValidationErrors_AndClientFailures()
    {
        var (vm, client, _) = CreateVm();

        // Missing run id.
        Assert.False(await vm.LoadFromServerAsync());
        Assert.True(vm.HasError);
        Assert.Contains("run id", vm.ErrorText);
        Assert.Empty(client.Calls);

        // Invalid seed.
        vm.RunId = "run_a1b2c3d4e5f60718";
        vm.SeedText = "-3";
        Assert.False(await vm.LoadFromServerAsync());
        Assert.Contains("Seed must be", vm.ErrorText);
        Assert.Empty(client.Calls);
        vm.SeedText = "abc";
        Assert.False(await vm.LoadFromServerAsync());
        Assert.Contains("Seed must be", vm.ErrorText);

        // Explicit seed is passed to the events endpoint; a previous error is cleared on the next attempt.
        vm.SeedText = "102";
        Assert.True(await vm.LoadFromServerAsync());
        Assert.False(vm.HasError);
        Assert.Equal(102, client.RequestedSeed);
        Assert.Equal(8, vm.Log!.EventCount);

        // Server failure surfaces through ErrorText, clears status and resets IsLoading.
        client.Failure = new SimRunClientException("Sim server error 404 (RUN_NOT_FOUND): Simulation run 'run_x' was not found.", 404);
        vm.SeedText = "";
        Assert.False(await vm.LoadFromServerAsync());
        Assert.True(vm.HasError);
        Assert.Contains("RUN_NOT_FOUND", vm.ErrorText);
        Assert.False(vm.HasStatus);
        Assert.False(vm.IsLoading);
        Assert.Equal(8, vm.Log!.EventCount); // previous successful load stays active

        // Blank server URL.
        client.Failure = null;
        vm.ServerUrl = "  ";
        vm.ErrorText = "";
        Assert.False(await vm.LoadFromServerAsync());
        Assert.Contains("server URL", vm.ErrorText);
    }

    [Fact]
    public async Task LoadFromFiles_LoadsRunAndEvents_OrEventsOnly_AndReportsErrors()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-playback-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string runPath = Path.Combine(dir, "run.json");
            string eventsPath = Path.Combine(dir, "events-101.ndjson");
            SimRunRecordJson.Save(runPath, SmallRecord());
            File.WriteAllText(eventsPath, SmallEvents);

            var (vm, _, _) = CreateVm();
            bool ok = await vm.LoadFromFilesAsync(runPath, eventsPath);

            Assert.True(ok);
            Assert.Equal(runPath, vm.RunJsonPath);
            Assert.Equal(eventsPath, vm.EventsPath);
            Assert.NotNull(vm.Run);
            Assert.True(vm.HasRun);
            Assert.Equal(60.0, vm.Duration, 9);
            Assert.Equal(8, vm.Log!.EventCount);
            Assert.Contains("run.json", vm.StatusText);
            Assert.Contains("events-101.ndjson", vm.StatusText);
            Assert.Equal("st_20", vm.PrimaryBottleneckId);

            // Events only: no run record → duration is the last event timestamp, no KPI data / bottleneck.
            var (eventsOnly, _, _) = CreateVm();
            Assert.True(await eventsOnly.LoadEventsOnlyAsync(eventsPath));
            Assert.Null(eventsOnly.Run);
            Assert.False(eventsOnly.HasRun);
            Assert.Equal(10.0, eventsOnly.Duration, 9);
            Assert.Equal("00:00 / 00:10", eventsOnly.TimeText);
            Assert.Equal("", eventsOnly.PrimaryBottleneckId);
            Assert.Empty(eventsOnly.BottleneckStationIds);
            Assert.Contains("Events only", eventsOnly.RunSummaryText);
            Assert.Contains("8", eventsOnly.RunSummaryText);

            // Missing events path.
            var (bad, _, _) = CreateVm();
            Assert.False(await bad.LoadFromFilesAsync(runPath, ""));
            Assert.Contains("events NDJSON file", bad.ErrorText);
            Assert.False(bad.HasStatus);

            // Non-existent file.
            Assert.False(await bad.LoadFromFilesAsync(runPath, Path.Combine(dir, "missing.ndjson")));
            Assert.Contains("not found", bad.ErrorText, StringComparison.OrdinalIgnoreCase);

            // Malformed events file reports the line error.
            string badEvents = Path.Combine(dir, "bad.ndjson");
            File.WriteAllText(badEvents, "{\"t\":0,\"type\":\"shift.change\",\"entityId\":\"s\",\"entityType\":\"shift\"}\nnot json\n");
            Assert.False(await bad.LoadFromFilesAsync(null, badEvents));
            Assert.Contains("Line 2", bad.ErrorText);
            Assert.False(bad.IsLoading);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void LoadFromJson_ReportsParseErrorsAndKeepsPreviousState()
    {
        var (vm, _, _) = CreateVm();

        Assert.False(vm.LoadFromJson("{not a run record", SmallEvents));
        Assert.True(vm.HasError);
        Assert.Contains("run record", vm.ErrorText);
        Assert.False(vm.HasEvents);

        Assert.False(vm.LoadFromJson(null, "garbage line"));
        Assert.Contains("Line 1", vm.ErrorText);
        Assert.False(vm.HasEvents);

        Assert.True(vm.LoadFromJson(SimRunRecordJson.Serialize(SmallRecord()), SmallEvents, "unit test"));
        Assert.False(vm.HasError);
        Assert.Equal(60.0, vm.Duration, 9);
        Assert.Equal(8, vm.Log!.EventCount);
        Assert.Contains("unit test", vm.StatusText);
        Assert.True(vm.HasRun);
        Assert.Equal("run_a1b2c3d4e5f60718", vm.Run!.RunId);
    }

    [Fact]
    public void PlayPauseAdvanceSpeedSeek_ControlEngineAndClock()
    {
        var (vm, _, clock) = CreateVm();
        Assert.True(vm.LoadFromJson(null, SmallEvents));
        Assert.Equal(10.0, vm.Duration, 9);
        Assert.Equal("00:00 / 00:10", vm.TimeText);

        int frameEvents = 0;
        vm.FrameChanged += _ => frameEvents++;

        // Not playing: ticks do nothing.
        clock.TickSeconds(1);
        Assert.Equal(0.0, vm.CurrentTime, 9);

        vm.Play();
        Assert.True(vm.IsPlaying);
        Assert.True(clock.IsRunning);
        Assert.Equal(1, clock.StartCount);
        Assert.True(vm.CanPause);
        Assert.False(vm.CanPlay);

        clock.TickSeconds(1);
        Assert.Equal(1.0, vm.CurrentTime, 9);
        Assert.Equal("00:01 / 00:10", vm.TimeText);
        Assert.Equal(1.0, vm.Engine!.CurrentTime, 9);
        Assert.True(frameEvents >= 1); // the tick raised FrameChanged

        // Speed selector updates the engine speed and the tick scaling.
        vm.SelectedSpeedOption = vm.SpeedOptions.Single(o => o.Speed == 10);
        Assert.Equal(10, vm.SelectedSpeed);
        Assert.Equal(10.0, vm.Engine.Speed, 9);
        clock.TickSeconds(0.5); // +5 s → 6.0
        Assert.Equal(6.0, vm.CurrentTime, 9);
        Assert.Equal("00:06 / 00:10", vm.TimeText);

        // Seek clamps to [0, Duration].
        vm.Seek(8);
        Assert.Equal(8.0, vm.CurrentTime, 9);
        vm.Seek(-5);
        Assert.Equal(0.0, vm.CurrentTime, 9);
        vm.Seek(999);
        Assert.Equal(10.0, vm.CurrentTime, 9);
        Assert.Equal(1, vm.CompletedUnits); // job finished at t = 10
        Assert.Equal(1, vm.CompletedOrders);
        vm.Seek(4);
        Assert.Equal(4.0, vm.CurrentTime, 9);
        Assert.Equal(0, vm.CompletedUnits);
        Assert.Equal(PlaybackMachineState.Blocked, vm.CurrentFrame!.StateOf("st_10"));
        Assert.Single(vm.CurrentFrame.ActiveJobs);

        // Slider two-way binding: writing CurrentTime seeks the engine.
        vm.CurrentTime = 2.0;
        Assert.Equal(2.0, vm.Engine.CurrentTime, 9);
        Assert.Equal(PlaybackMachineState.Processing, vm.CurrentFrame.StateOf("st_10"));

        // Advancing past the end clamps to Duration, pauses the engine and stops the clock.
        vm.Seek(8);
        clock.TickSeconds(0.5); // 8 + 5 → clamped to 10
        Assert.Equal(10.0, vm.CurrentTime, 9);
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        Assert.False(vm.CanPause);
        Assert.True(vm.CanPlay);
        Assert.Equal(1, vm.CompletedUnits);

        // Play at the end restarts from 0 and the clock runs again.
        vm.Play();
        Assert.True(vm.IsPlaying);
        Assert.Equal(0.0, vm.CurrentTime, 9);
        Assert.True(clock.IsRunning);

        vm.Pause();
        Assert.False(vm.IsPlaying);
        Assert.False(clock.IsRunning);
        clock.TickSeconds(1);
        Assert.Equal(0.0, vm.CurrentTime, 9);

        vm.TogglePlay();
        Assert.True(vm.IsPlaying);
        vm.TogglePlay();
        Assert.False(vm.IsPlaying);
    }

    [Fact]
    public void Speed_ClampsAndKeepsOptionInSync()
    {
        var (vm, _, _) = CreateVm();
        Assert.True(vm.LoadFromJson(null, SmallEvents));

        vm.SelectedSpeed = 30;
        Assert.Equal(30, vm.SelectedSpeed);
        Assert.Same(vm.SpeedOptions.Single(o => o.Speed == 30), vm.SelectedSpeedOption);
        Assert.Equal(30.0, vm.Engine!.Speed, 9);

        vm.SelectedSpeed = 500;
        Assert.Equal(60, vm.SelectedSpeed);
        Assert.Equal(60.0, vm.Engine.Speed, 9);
        Assert.Equal(60, vm.SelectedSpeedOption!.Speed);

        vm.SelectedSpeed = 0;
        Assert.Equal(1, vm.SelectedSpeed);
        Assert.Equal(1.0, vm.Engine.Speed, 9);

        // A speed without a preset option clears the selected option but still drives the engine.
        vm.SelectedSpeed = 3;
        Assert.Equal(3, vm.SelectedSpeed);
        Assert.Null(vm.SelectedSpeedOption);
        Assert.Equal(3.0, vm.Engine.Speed, 9);
    }

    [Fact]
    public async Task SelectedStation_ShowsFormattedKpiPanel_BottleneckBadge_OrNoDataWithoutRun()
    {
        var (vm, _, _) = CreateVm();
        vm.RunId = "run_a1b2c3d4e5f60718";
        Assert.True(await vm.LoadFromServerAsync());
        var run = vm.Run!;
        var agg = run.FindAggregateStation("st_20")!;

        vm.SelectStation("st_20");
        Assert.Equal("st_20", vm.SelectedStationId);
        Assert.True(vm.HasSelectedStation);
        var panel = vm.SelectedStationStats!;
        Assert.Equal("st_20", panel.StationId);
        Assert.Equal("Machining center [st_20]", panel.Title);
        Assert.True(panel.HasData);
        Assert.False(panel.HasNoData);
        Assert.True(panel.IsBottleneck);
        Assert.Equal("Bottleneck #1", panel.BottleneckBadge);
        Assert.Equal("75.5%", panel.UtilizationText);
        Assert.Equal(agg.Utilization.ToString("0.0%", CultureInfo.InvariantCulture), panel.UtilizationText);
        Assert.Equal("69.0%", panel.OeeText);
        Assert.Equal(agg.Oee.ToString("0.0%", CultureInfo.InvariantCulture), panel.OeeText);
        Assert.Equal("2.1%", panel.BlockedText);
        Assert.Equal("11.2%", panel.StarvedText);
        Assert.Equal("408", panel.CompletedText);

        // Non-bottleneck station: no badge.
        vm.SelectStation("st_30");
        panel = vm.SelectedStationStats!;
        Assert.Equal("Washer [st_30]", panel.Title);
        Assert.False(panel.IsBottleneck);
        Assert.Equal("", panel.BottleneckBadge);
        Assert.Equal("43.9%", panel.UtilizationText);
        Assert.Equal("408", panel.CompletedText);

        // A station with no KPI row still shows the panel without data.
        vm.SelectStation("st_missing");
        Assert.True(vm.HasSelectedStation);
        Assert.False(vm.SelectedStationStats!.HasData);
        Assert.True(vm.SelectedStationStats.HasNoData);
        Assert.Equal("–", vm.SelectedStationStats.UtilizationText);

        // Clearing the selection hides the panel.
        vm.SelectStation(null);
        Assert.False(vm.HasSelectedStation);
        Assert.Null(vm.SelectedStationStats);
        Assert.Null(vm.SelectedStationId);

        // Events-only playback: selected station panel has no KPI data, no bottleneck.
        var (eventsOnly, _, _) = CreateVm();
        Assert.True(eventsOnly.LoadFromJson(null, SmallEvents));
        eventsOnly.SelectStation("st_10");
        Assert.True(eventsOnly.HasSelectedStation);
        Assert.False(eventsOnly.SelectedStationStats!.HasData);
        Assert.True(eventsOnly.SelectedStationStats.HasNoData);
        Assert.False(eventsOnly.SelectedStationStats.IsBottleneck);
        Assert.Equal("–", eventsOnly.SelectedStationStats.UtilizationText);
        Assert.Equal("–", eventsOnly.SelectedStationStats.OeeText);
        Assert.Equal("–", eventsOnly.SelectedStationStats.CompletedText);
        Assert.Equal("", eventsOnly.PrimaryBottleneckId);
    }

    [Fact]
    public void ShowBottlenecksToggle_RaisesStateChanged_BottleneckIdsContainOnlyPrimary()
    {
        var (vm, _, _) = CreateVm();
        int stateChanges = 0;
        vm.StateChanged += () => stateChanges++;
        Assert.True(vm.LoadFromJson(SimRunRecordJson.Serialize(SmallRecord()), SmallEvents));
        int afterLoad = stateChanges;

        vm.ShowBottlenecks = false;
        Assert.Equal(afterLoad + 1, stateChanges);
        Assert.Equal(new[] { "st_20" }, vm.BottleneckStationIds.ToArray());
        vm.ShowBottlenecks = true;
        Assert.Equal(afterLoad + 2, stateChanges);

        // Run without any KPI data → no bottleneck highlight.
        var bare = new SimRunRecord { RunId = "run_bare", ScenarioId = "scn_bare", Status = "COMPLETED" };
        Assert.True(vm.LoadFromJson(SimRunRecordJson.Serialize(bare), SmallEvents));
        Assert.Equal("", vm.PrimaryBottleneckId);
        Assert.Empty(vm.BottleneckStationIds);
        Assert.Equal("run_bare", vm.Run!.RunId);
    }

    [Fact]
    public void Reset_ClearsRunLogAndStopsClock()
    {
        var (vm, _, clock) = CreateVm();
        Assert.True(vm.LoadFromJson(SimRunRecordJson.Serialize(SmallRecord()), SmallEvents));
        vm.SelectedStationId = "st_20";
        vm.SelectStation("st_20");
        vm.Play();
        Assert.True(clock.IsRunning);
        int stateChanges = 0;
        vm.StateChanged += () => stateChanges++;

        vm.Reset();

        Assert.Equal(1, stateChanges);
        Assert.False(clock.IsRunning);
        Assert.Null(vm.Run);
        Assert.Null(vm.Log);
        Assert.Null(vm.Engine);
        Assert.Null(vm.CurrentFrame);
        Assert.False(vm.HasEvents);
        Assert.False(vm.HasRun);
        Assert.False(vm.IsPlaying);
        Assert.Equal(0.0, vm.Duration);
        Assert.Equal(0.0, vm.CurrentTime);
        Assert.Equal("00:00 / 00:00", vm.TimeText);
        Assert.Equal(0, vm.CompletedUnits);
        Assert.Equal(0, vm.CompletedOrders);
        Assert.Equal(0, vm.ActiveJobCount);
        Assert.Equal("", vm.RunSummaryText);
        Assert.Equal("", vm.ErrorText);
        Assert.Equal("", vm.StatusText);
        Assert.Equal("", vm.PrimaryBottleneckId);
        Assert.Empty(vm.BottleneckStationIds);
        Assert.False(vm.HasSelectedStation);
        Assert.Null(vm.SelectedStationId);

        // The command wrapper behaves the same.
        Assert.True(vm.LoadFromJson(null, SmallEvents));
        vm.ResetPlaybackCommand.Execute(null);
        Assert.False(vm.HasEvents);
    }

    [Fact]
    public void RefreshLayout_RebuildsEngineKeepingTimePlayStateSpeedAndSelection()
    {
        PlaybackLayout current = PlaybackTestData.Layout4();
        var (vm, _, clock) = CreateVm(() => current);
        Assert.True(vm.LoadFromJson(SimRunRecordJson.Serialize(SmallRecord()), SmallEvents));
        vm.SelectedSpeed = 5;
        vm.Seek(5);
        vm.SelectStation("st_10");
        vm.Play();
        Assert.True(vm.IsPlaying);
        Assert.Equal(1, clock.StartCount);

        var moved = new PlaybackLayout(new[]
        {
            new PlaybackStation("st_10", "Lathe", new Vector3D<float>(100, 2, 0), 0),
            new PlaybackStation("st_20", "Machining center", new Vector3D<float>(110, 2, 0), 1),
            new PlaybackStation("st_30", "Washer", new Vector3D<float>(120, 2, 0), 2),
            new PlaybackStation("st_40", "Laser marker", new Vector3D<float>(130, 2, 0), 3)
        });
        current = moved;

        vm.RefreshLayout();

        Assert.Equal(moved, vm.Layout);
        Assert.Equal(new Vector3D<float>(100, 2, 0), vm.Engine!.Layout.Stations[0].Position);
        Assert.Equal(5.0, vm.CurrentTime, 9);
        Assert.Equal(5.0, vm.Engine.CurrentTime, 9);
        Assert.True(vm.IsPlaying);
        Assert.True(clock.IsRunning);
        Assert.Equal(2, clock.StartCount);
        Assert.Equal(5.0, vm.Engine.Speed, 9);
        Assert.True(vm.HasSelectedStation);
        Assert.Equal("st_10", vm.SelectedStationStats!.StationId);
        vm.Pause();
        Assert.False(vm.IsPlaying);
    }
}
