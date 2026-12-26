using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlaybackEngineTests
{
    private static string Json(double t, string type, string entityId, string entityType, string? extra = null)
        => PlaybackTestData.EventLine(t, type, entityId, entityType, extra);

    private static void AssertPosition(float x, float y, float z, Vector3D<float> actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, x - tolerance, x + tolerance);
        Assert.InRange(actual.Y, y - tolerance, y + tolerance);
        Assert.InRange(actual.Z, z - tolerance, z + tolerance);
    }

    [Fact]
    public void MachineStates_LookupBeforeBetweenAndAfterEvents_DefaultsToIdle()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"processing\",\"orderId\":\"wo_1\""),
            Json(0, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"idle\""),
            Json(5, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"blocked\""),
            Json(10, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"idle\""),
            Json(12, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"down\",\"data\":{\"reason\":\"failure\"}"),
            Json(15, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"setup\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());
        int frameEvents = 0;
        engine.FrameChanged += _ => frameEvents++;

        Assert.Equal(15.0, engine.Duration, 9);
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.Equal(4, engine.CurrentFrame.Stations.Count);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_10"));
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_20"));
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_30"));
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_40"));
        Assert.Equal("wo_1", engine.CurrentFrame.Stations[0].OrderId);

        engine.Seek(4.999);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_10"));
        engine.Seek(5);
        Assert.Equal(PlaybackMachineState.Blocked, engine.CurrentFrame.StateOf("st_10"));
        Assert.Null(engine.CurrentFrame.Stations[0].OrderId);
        engine.Seek(9.999);
        Assert.Equal(PlaybackMachineState.Blocked, engine.CurrentFrame.StateOf("st_10"));
        engine.Seek(10);
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_10"));
        engine.Seek(12);
        Assert.Equal(PlaybackMachineState.Down, engine.CurrentFrame.StateOf("st_20"));
        engine.Seek(14.999);
        Assert.Equal(PlaybackMachineState.Down, engine.CurrentFrame.StateOf("st_20"));
        engine.Seek(15);
        Assert.Equal(PlaybackMachineState.Setup, engine.CurrentFrame.StateOf("st_20"));
        Assert.Equal(7, frameEvents); // one FrameChanged per Seek above

        // Clamping: negative → 0, beyond duration → duration.
        engine.Seek(-50);
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_10"));
        engine.Seek(9999);
        Assert.Equal(15.0, engine.CurrentTime, 9);
        Assert.Equal(PlaybackMachineState.Setup, engine.CurrentFrame.StateOf("st_20"));
        engine.Seek(double.NaN);
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.Equal(10, frameEvents);

        // Unknown stations read as idle.
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_unknown"));
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf(null));
    }

    [Fact]
    public void PlayStepPauseSpeed_ClampsSpeedAndEndOfTimeline()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"processing\""),
            Json(100, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"idle\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());
        int ended = 0;
        engine.PlaybackEnded += () => ended++;

        Assert.False(engine.IsPlaying);
        Assert.False(engine.Step(1.0));
        Assert.Equal(0.0, engine.CurrentTime, 9);

        // Speed is clamped to 1–60×.
        engine.Speed = 100;
        Assert.Equal(60.0, engine.Speed);
        engine.Speed = 0.1;
        Assert.Equal(1.0, engine.Speed);
        engine.Speed = double.NaN;
        Assert.Equal(1.0, engine.Speed);
        Assert.Equal(1.0, PlaybackEngine.ClampSpeed(-5));
        Assert.Equal(60.0, PlaybackEngine.ClampSpeed(999));
        Assert.Equal(10.0, PlaybackEngine.ClampSpeed(10));

        Assert.True(engine.Play());
        Assert.True(engine.IsPlaying);
        engine.Speed = 10;
        Assert.True(engine.Step(0.5)); // 5 s
        Assert.Equal(5.0, engine.CurrentTime, 9);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_10"));

        Assert.True(engine.Step(0.5, 30)); // +15 s → 20 s (explicit speed overrides Speed)
        Assert.Equal(20.0, engine.CurrentTime, 9);

        engine.Pause();
        Assert.False(engine.IsPlaying);
        Assert.False(engine.Step(1.0));
        Assert.Equal(20.0, engine.CurrentTime, 9);

        // Resume with the Speed property and hit the end of the timeline: clamped, paused, PlaybackEnded raised once.
        engine.Speed = 60;
        Assert.True(engine.Play());
        Assert.True(engine.Step(10.0)); // 20 + 600 → clamped to 100
        Assert.Equal(100.0, engine.CurrentTime, 9);
        Assert.False(engine.IsPlaying);
        Assert.Equal(1, ended);
        Assert.Equal(PlaybackMachineState.Idle, engine.CurrentFrame.StateOf("st_10"));
        Assert.False(engine.Step(1.0));
        Assert.Equal(1, ended);

        // Play at the end restarts from 0.
        Assert.True(engine.Play());
        Assert.True(engine.IsPlaying);
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.True(engine.Step(0.5)); // 30 s at 60×
        Assert.Equal(30.0, engine.CurrentTime, 9);
        engine.Pause();

        // Reset rewinds and pauses.
        engine.Reset();
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.False(engine.IsPlaying);
    }

    [Fact]
    public void Jobs_QueueProcessingAndLinearInterpolationBetweenStations()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.JobArrive, "job_1", SimEventEntityTypes.Job, "\"orderId\":\"wo_1\",\"productId\":\"p_A\",\"stationId\":\"st_10\",\"data\":{\"unit\":1}"),
            Json(2, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"orderId\":\"wo_1\",\"productId\":\"p_A\",\"stationId\":\"st_10\",\"data\":{\"visit\":1}"),
            Json(10, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"orderId\":\"wo_1\",\"productId\":\"p_A\",\"stationId\":\"st_10\",\"data\":{\"scrapped\":false,\"cycleTime\":8}"),
            Json(20, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_20\",\"data\":{\"visit\":2}"),
            Json(30, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            Json(35, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_30\",\"data\":{\"visit\":3}"),
            Json(40, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_30\""),
            Json(42, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_40\",\"data\":{\"visit\":4}"),
            Json(45, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_40\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());

        // Arrived, not started yet.
        engine.Seek(0);
        var job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal("job_1", job.JobId);
        Assert.Equal("wo_1", job.OrderId);
        Assert.Equal("p_A", job.ProductId);
        Assert.Equal(JobMovePhase.Queued, job.Phase);
        Assert.Equal("st_10", job.StationId);
        AssertPosition(0, 1, 0, job.Position);

        engine.Seek(1);
        Assert.Equal(JobMovePhase.Queued, Assert.Single(engine.CurrentFrame.ActiveJobs).Phase);

        // Processing at st_10.
        engine.Seek(2);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Processing, job.Phase);
        AssertPosition(0, 1, 0, job.Position);
        engine.Seek(9.9);
        Assert.Equal(JobMovePhase.Processing, Assert.Single(engine.CurrentFrame.ActiveJobs).Phase);

        // Moving st_10 → st_20 between finish@10 and start@20.
        engine.Seek(15);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Moving, job.Phase);
        Assert.Equal("st_10", job.FromStationId);
        Assert.Equal("st_20", job.ToStationId);
        Assert.Equal("st_20", job.StationId);
        Assert.Equal(0.5, job.Progress, 9);
        AssertPosition(5, 1, 0, job.Position);
        engine.Seek(10); // at the finish instant the job is already moving (progress 0)
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Moving, job.Phase);
        AssertPosition(0, 1, 0, job.Position);
        engine.Seek(12.5);
        AssertPosition(2.5f, 1, 0, Assert.Single(engine.CurrentFrame.ActiveJobs).Position);

        // Processing at st_20 (at the start instant the job is processing there).
        engine.Seek(20);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Processing, job.Phase);
        Assert.Equal("st_20", job.StationId);
        AssertPosition(10, 1, 0, job.Position);

        // Second transfer: st_20 → st_30 over [30, 35].
        engine.Seek(32.5);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Moving, job.Phase);
        AssertPosition(15, 1, 0, job.Position);
        Assert.Equal(0.5, job.Progress, 9);

        // Transfer st_30 → st_40 over [40, 42].
        engine.Seek(41);
        AssertPosition(25, 1, 0, Assert.Single(engine.CurrentFrame.ActiveJobs).Position);

        // Last visit: active until the terminal finish at 45, then completed.
        engine.Seek(44.9);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Processing, job.Phase);
        AssertPosition(30, 1, 0, job.Position);
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);
        engine.Seek(45);
        Assert.Empty(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(1, engine.CurrentFrame.CompletedUnits);
        engine.Seek(60);
        Assert.Empty(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(1, engine.CurrentFrame.CompletedUnits);
    }

    [Fact]
    public void Jobs_TerminalFinishRules_ScrapRouteEndAndSnapFallback()
    {
        var log = PlaybackTestData.Log(
            // job_scrap: scrapped at st_20 → terminal, not a completed unit.
            Json(0, SimEventTypes.JobArrive, "job_scrap", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"stationId\":\"st_10\""),
            Json(1, SimEventTypes.JobStart, "job_scrap", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(2, SimEventTypes.JobFinish, "job_scrap", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(3, SimEventTypes.JobStart, "job_scrap", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            Json(6, SimEventTypes.JobFinish, "job_scrap", SimEventEntityTypes.Job, "\"stationId\":\"st_20\",\"data\":{\"scrapped\":true}"),
            // job_partial: unscrapped but its terminal finish is not the last route station (log cut short).
            Json(0, SimEventTypes.JobArrive, "job_partial", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"stationId\":\"st_10\""),
            Json(1, SimEventTypes.JobStart, "job_partial", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(4, SimEventTypes.JobFinish, "job_partial", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(5, SimEventTypes.JobStart, "job_partial", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            Json(8, SimEventTypes.JobFinish, "job_partial", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            // job_snap: only arrive/start (no finish) → snaps to station positions, active until the end.
            Json(0, SimEventTypes.JobArrive, "job_snap", SimEventEntityTypes.Job, "\"productId\":\"p_B\",\"stationId\":\"st_10\""),
            Json(1, SimEventTypes.JobStart, "job_snap", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(4, SimEventTypes.JobStart, "job_snap", SimEventEntityTypes.Job, "\"stationId\":\"st_30\""),
            // job_good: full p_A route finishing at st_40 → completed unit.
            Json(0, SimEventTypes.JobArrive, "job_good", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"stationId\":\"st_10\""),
            Json(1, SimEventTypes.JobStart, "job_good", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(10, SimEventTypes.JobFinish, "job_good", SimEventEntityTypes.Job, "\"stationId\":\"st_40\""),
            // job_noroute: no productId / no route → any unscrapped terminal finish counts.
            Json(0, SimEventTypes.JobArrive, "job_noroute", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(11, SimEventTypes.JobStart, "job_noroute", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(12, SimEventTypes.JobFinish, "job_noroute", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());
        Assert.Equal(12.0, engine.Duration, 9);

        // t = 3: every job is still active, listed in first-appearance order.
        engine.Seek(3);
        Assert.Equal(new[] { "job_scrap", "job_partial", "job_snap", "job_good", "job_noroute" }, engine.CurrentFrame.ActiveJobs.Select(j => j.JobId).ToArray());
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);

        // job_snap snaps: at 3.999 it is still at st_10, at 4.0 it is at st_30 (no interpolation without finish events).
        engine.Seek(3.999);
        var snap = engine.CurrentFrame.ActiveJobs.Single(j => j.JobId == "job_snap");
        Assert.Equal(JobMovePhase.Processing, snap.Phase);
        AssertPosition(0, 1, 0, snap.Position);
        engine.Seek(4);
        snap = engine.CurrentFrame.ActiveJobs.Single(j => j.JobId == "job_snap");
        Assert.Equal("st_30", snap.StationId);
        AssertPosition(20, 1, 0, snap.Position);

        // t = 6: scrap job gone (terminal finish), partial job still waiting/moving until 8, snap active, good + noroute active.
        engine.Seek(6);
        Assert.DoesNotContain(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_scrap");
        Assert.Contains(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_partial");
        Assert.Contains(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_snap");
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);

        // t = 8: partial finished at st_20 (not route end) → no completed unit.
        engine.Seek(8);
        Assert.DoesNotContain(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_partial");
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);

        // t = 10: good completes at st_40 → 1 completed unit; noroute still active; snap still active (no finish).
        engine.Seek(10);
        Assert.Equal(1, engine.CurrentFrame.CompletedUnits);
        Assert.DoesNotContain(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_good");
        Assert.Contains(engine.CurrentFrame.ActiveJobs, j => j.JobId == "job_noroute");

        // t = 12: noroute completes (any unscrapped terminal finish without a known route) → 2 completed units; snap remains active at the end.
        engine.Seek(12);
        Assert.Equal(2, engine.CurrentFrame.CompletedUnits);
        var remaining = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal("job_snap", remaining.JobId);
        AssertPosition(20, 1, 0, remaining.Position);
    }

    [Fact]
    public void Jobs_InferStationFromProductRouteAndVisit_WhenStationIdIsMissing()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.JobStart, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"data\":{\"visit\":2}"),
            Json(5, SimEventTypes.JobFinish, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\""),
            Json(6, SimEventTypes.JobStart, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"data\":{\"visit\":3}"),
            Json(7, SimEventTypes.JobFinish, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\""),
            Json(8, SimEventTypes.JobStart, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\",\"data\":{\"visit\":4}"),
            Json(9, SimEventTypes.JobFinish, "job_x", SimEventEntityTypes.Job, "\"productId\":\"p_A\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());

        // t=2: processing at route[visit-1] = route[1] = st_20 (x = 10).
        engine.Seek(2);
        var job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal("st_20", job.StationId);
        AssertPosition(10, 1, 0, job.Position);

        // t=5.5: transferring st_20 → st_30 (x = 15).
        engine.Seek(5.5);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(JobMovePhase.Moving, job.Phase);
        Assert.Equal("st_20", job.FromStationId);
        Assert.Equal("st_30", job.ToStationId);
        AssertPosition(15, 1, 0, job.Position);

        // t=8.5: processing at st_40 (x = 30).
        engine.Seek(8.5);
        job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal("st_40", job.StationId);
        AssertPosition(30, 1, 0, job.Position);

        // Terminal finish at route[^1] → completed unit.
        engine.Seek(9);
        Assert.Empty(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(1, engine.CurrentFrame.CompletedUnits);
    }

    [Fact]
    public void Buffers_TrackPushPopOccupancyPerStation()
    {
        var log = PlaybackTestData.Log(
            Json(1, SimEventTypes.BufferPush, "st_10.in", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\",\"data\":{\"jobId\":\"job_1\",\"occupancy\":1,\"capacity\":8}"),
            Json(2, SimEventTypes.BufferPush, "st_10.in", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\",\"data\":{\"jobId\":\"job_2\",\"occupancy\":2,\"capacity\":8}"),
            Json(3, SimEventTypes.BufferPop, "st_10.in", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\",\"data\":{\"jobId\":\"job_1\",\"occupancy\":1,\"capacity\":8}"),
            Json(4, SimEventTypes.BufferPush, "st_10.out", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\""),
            Json(5, SimEventTypes.BufferPush, "st_10.out", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\""),
            Json(6, SimEventTypes.BufferPop, "st_10.out", SimEventEntityTypes.Buffer, "\"stationId\":\"st_10\""),
            Json(7, SimEventTypes.BufferPush, "st_30.in", SimEventEntityTypes.Buffer),
            Json(8, SimEventTypes.BufferPush, "st_20.hold", SimEventEntityTypes.Buffer, "\"stationId\":\"st_20\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());

        engine.Seek(0);
        Assert.Equal(0, engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10").BufferIn);

        engine.Seek(1);
        Assert.Equal(1, engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10").BufferIn);
        engine.Seek(2);
        var st10 = engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10");
        Assert.Equal(2, st10.BufferIn);
        Assert.Equal(0, st10.BufferOut);
        Assert.Equal(2, st10.BufferTotal);

        engine.Seek(3);
        Assert.Equal(1, engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10").BufferIn);

        // Push/pop without an occupancy payload fall back to +/-1 running counts.
        engine.Seek(4);
        st10 = engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10");
        Assert.Equal(1, st10.BufferIn);
        Assert.Equal(1, st10.BufferOut);
        engine.Seek(5);
        Assert.Equal(2, engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10").BufferOut);
        engine.Seek(6);
        st10 = engine.CurrentFrame.Stations.Single(s => s.StationId == "st_10");
        Assert.Equal(1, st10.BufferIn);
        Assert.Equal(1, st10.BufferOut);
        Assert.Equal(2, st10.BufferTotal);

        // Buffer without a stationId infers the station from the entityId prefix ("st_30.in").
        engine.Seek(7);
        var st30 = engine.CurrentFrame.Stations.Single(s => s.StationId == "st_30");
        Assert.Equal(1, st30.BufferIn);

        // Unknown buffer suffix counts as "other" on the station.
        engine.Seek(8);
        var st20 = engine.CurrentFrame.Stations.Single(s => s.StationId == "st_20");
        Assert.Equal(1, st20.BufferOther);
        Assert.Equal(1, st20.BufferTotal);
        Assert.Equal(0, st20.BufferIn + st20.BufferOut);
    }

    [Fact]
    public void CompletedOrders_AndEventsOnlyFallbackForCompletedUnits()
    {
        // No job events at all (minimal detail): completed units follow cumulative order.done produced.
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"down\",\"data\":{\"reason\":\"failure\"}"),
            Json(5, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"processing\",\"data\":{\"reason\":\"repaired\"}"),
            Json(10, SimEventTypes.OrderDone, "wo_1", SimEventEntityTypes.Order, "\"orderId\":\"wo_1\",\"data\":{\"produced\":5,\"scrap\":1}"),
            Json(20, SimEventTypes.OrderDone, "wo_2", SimEventEntityTypes.Order, "\"orderId\":\"wo_2\",\"data\":{\"produced\":3,\"scrap\":0}"),
            Json(20, SimEventTypes.OrderDone, "wo_3", SimEventEntityTypes.Order, "\"orderId\":\"wo_3\",\"data\":{\"produced\":2,\"scrap\":2}"));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());

        Assert.Empty(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(PlaybackMachineState.Down, engine.CurrentFrame.StateOf("st_20"));
        engine.Seek(0);
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);
        Assert.Equal(0, engine.CurrentFrame.CompletedOrders);
        engine.Seek(9.99);
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);
        engine.Seek(10);
        Assert.Equal(5, engine.CurrentFrame.CompletedUnits);
        Assert.Equal(1, engine.CurrentFrame.CompletedOrders);
        engine.Seek(20);
        Assert.Equal(10, engine.CurrentFrame.CompletedUnits);
        Assert.Equal(3, engine.CurrentFrame.CompletedOrders);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_20"));
    }

    [Fact]
    public void EmptyLog_IsSafe_AndExplicitHorizonAllowsPlayback()
    {
        var engine = new PlaybackEngine(PlaybackEventLog.Empty, PlaybackTestData.Layout4());
        Assert.True(engine.IsEmpty);
        Assert.Equal(0.0, engine.Duration);
        Assert.Equal(4, engine.CurrentFrame.Stations.Count);
        Assert.All(engine.CurrentFrame.Stations, s => Assert.Equal(PlaybackMachineState.Idle, s.State));
        Assert.Empty(engine.CurrentFrame.ActiveJobs);
        Assert.Equal(0, engine.CurrentFrame.CompletedUnits);
        engine.Seek(50);
        Assert.Equal(0.0, engine.CurrentTime, 9);
        Assert.False(engine.Play());
        Assert.False(engine.IsPlaying);
        Assert.False(engine.Step(1));

        // Empty log with an explicit horizon acts as an idle timeline of that length.
        var horizonEngine = new PlaybackEngine(PlaybackEventLog.LoadText("", horizon: 100), PlaybackTestData.Layout4()) { Speed = 10 };
        Assert.Equal(100.0, horizonEngine.Duration);
        Assert.True(horizonEngine.Play());
        Assert.True(horizonEngine.Step(1));
        Assert.Equal(10.0, horizonEngine.CurrentTime, 9);
        horizonEngine.Seek(100);
        Assert.Equal(100.0, horizonEngine.CurrentTime, 9);
        Assert.Empty(horizonEngine.CurrentFrame.ActiveJobs);
    }

    [Fact]
    public void ManyJobs_StabbingQueryReturnsOnlyActiveJobsInDeterministicOrder()
    {
        const int jobCount = 500;
        var lines = new List<string>();
        for (int k = 0; k < jobCount; k++)
        {
            double start = k * 10.0;
            lines.Add(Json(start, SimEventTypes.JobArrive, $"job_{k}", SimEventEntityTypes.Job, "\"productId\":\"p_S\",\"stationId\":\"st_10\""));
            lines.Add(Json(start, SimEventTypes.JobStart, $"job_{k}", SimEventEntityTypes.Job, "\"productId\":\"p_S\",\"stationId\":\"st_10\""));
            lines.Add(Json(start + 25, SimEventTypes.JobFinish, $"job_{k}", SimEventEntityTypes.Job, "\"productId\":\"p_S\",\"stationId\":\"st_10\""));
        }
        var layout = new PlaybackLayout(
            new[] { new PlaybackStation("st_10", "S", new Vector3D<float>(0, 1, 0), 0) },
            new Dictionary<string, IReadOnlyList<string>> { ["p_S"] = new[] { "st_10" } });
        var engine = new PlaybackEngine(PlaybackEventLog.LoadText(string.Join("\n", lines)), layout);
        Assert.Equal((jobCount - 1) * 10.0 + 25, engine.Duration, 9); // last finish at 499 * 10 + 25 = 5015

        // At t = 1000 the intervals of jobs 98 [980, 1005), 99 [990, 1015) and 100 [1000, 1025) overlap.
        engine.Seek(1000);
        Assert.Equal(new[] { "job_98", "job_99", "job_100" }, engine.CurrentFrame.ActiveJobs.Select(j => j.JobId).ToArray());
        Assert.All(engine.CurrentFrame.ActiveJobs, j => Assert.Equal(JobMovePhase.Processing, j.Phase));

        engine.Seek(1005); // job_98 finished (half-open interval), 99 and 100 still active
        Assert.Equal(new[] { "job_99", "job_100" }, engine.CurrentFrame.ActiveJobs.Select(j => j.JobId).ToArray());
        Assert.Equal(99, engine.CurrentFrame.CompletedUnits); // k*10 + 25 <= 1005 → k = 0..98 → 99 jobs
        engine.Seek(1015); // job_99 finished; job_101 started at 1010
        Assert.Equal(new[] { "job_100", "job_101" }, engine.CurrentFrame.ActiveJobs.Select(j => j.JobId).ToArray());
        engine.Seek(1025); // job_100 finished (half-open interval)
        Assert.Equal(new[] { "job_101", "job_102" }, engine.CurrentFrame.ActiveJobs.Select(j => j.JobId).ToArray());
        Assert.Equal(101, engine.CurrentFrame.CompletedUnits); // k*10 + 25 <= 1025 → k <= 100 → 101 jobs

        // Repeated forward / backward seeks are deterministic.
        var first = engine.Seek(2500).ActiveJobs.Select(j => j.JobId).ToArray();
        engine.Seek(10);
        var second = engine.Seek(2500).ActiveJobs.Select(j => j.JobId).ToArray();
        Assert.Equal(first, second);
        Assert.Equal(new[] { "job_248", "job_249", "job_250" }, second);
    }

    [Fact]
    public void StationsDiscoveredFromEvents_AreReported_JobsWithoutPositionsAreSkipped()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.MachineState, "st_ghost", SimEventEntityTypes.Machine, "\"state\":\"processing\""),
            Json(0, SimEventTypes.JobArrive, "job_g", SimEventEntityTypes.Job, "\"stationId\":\"st_ghost\""),
            Json(1, SimEventTypes.JobStart, "job_g", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());

        engine.Seek(0.5);
        Assert.Equal(5, engine.CurrentFrame.Stations.Count);
        Assert.Equal("st_ghost", engine.CurrentFrame.Stations[^1].StationId);
        Assert.Equal(PlaybackMachineState.Processing, engine.CurrentFrame.StateOf("st_ghost"));
        // The job sits at st_ghost, which has no position in the layout → not rendered as a marker.
        Assert.Empty(engine.CurrentFrame.ActiveJobs);

        engine.Seek(1);
        var job = Assert.Single(engine.CurrentFrame.ActiveJobs);
        Assert.Equal("st_10", job.StationId);
        AssertPosition(0, 1, 0, job.Position);
    }

    [Fact]
    public void PositionalMoves_MatchEventTimes_AcrossDenseSeeks()
    {
        var log = PlaybackTestData.Log(
            Json(0, SimEventTypes.JobArrive, "job_1", SimEventEntityTypes.Job, "\"productId\":\"p_B\",\"stationId\":\"st_10\""),
            Json(0, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(2, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            Json(6, SimEventTypes.JobStart, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_30\""),
            Json(8, SimEventTypes.JobFinish, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_30\""));
        var engine = new PlaybackEngine(log, PlaybackTestData.Layout4());
        Assert.Equal(8.0, engine.Duration, 9);

        // Dense forward seeks match fresh engines seeking directly to the same time.
        for (double t = 0; t <= 8.0 + 1e-9; t += 0.125)
        {
            var dense = engine.Seek(t);
            string denseJobs = string.Join(";", dense.ActiveJobs.Select(j => $"{j.JobId}@{j.Phase}:{j.Position.X:0.###}"));
            int denseUnits = dense.CompletedUnits;

            var fresh = new PlaybackEngine(log, PlaybackTestData.Layout4()).Seek(t);
            string freshJobs = string.Join(";", fresh.ActiveJobs.Select(j => $"{j.JobId}@{j.Phase}:{j.Position.X:0.###}"));
            Assert.Equal(freshJobs, denseJobs);
            Assert.Equal(fresh.CompletedUnits, denseUnits);
            Assert.Equal(fresh.CompletedOrders, dense.CompletedOrders);
            Assert.Equal(fresh.Stations.Select(s => s.State).ToArray(), dense.Stations.Select(s => s.State).ToArray());
        }
    }

    [Fact]
    public void PlaybackTime_FormatsMinutesAndSeconds()
    {
        Assert.Equal("00:00", PlaybackTime.Format(0));
        Assert.Equal("00:10", PlaybackTime.Format(10.9));
        Assert.Equal("01:05", PlaybackTime.Format(65));
        Assert.Equal("480:00", PlaybackTime.Format(28800));
        Assert.Equal("00:00", PlaybackTime.Format(-5));
        Assert.Equal("00:10 / 08:00", PlaybackTime.FormatClock(10, 480));
    }
}
