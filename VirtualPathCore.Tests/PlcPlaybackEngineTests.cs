using System.Collections.Generic;
using System.Linq;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlcPlaybackEngineTests
{
    private static PlcPlaybackEngine CylinderEngine()
        => new(PlcTestData.ClosedLoopCylinderDocument(), PlcTestData.ClosedLoopCylinderResult());

    [Fact]
    public void ExposesDurationScanCycleScanCountOutputsAndDevices()
    {
        PlcPlaybackEngine engine = CylinderEngine();
        Assert.Equal(1000, engine.DurationMs);
        Assert.Equal(10, engine.ScanCycleMs);
        Assert.Equal(101, engine.ScanCount);
        Assert.Equal(new[] { "Q0.0", "Q0.1", "Q0.2", "Q0.3", "Q0.4", "Q0.5" }, engine.OutputAddresses.ToArray());
        Assert.Equal(2, engine.Devices.Count);
    }

    [Fact]
    public void FrameAt_InterpolatesCylinderTravelAndResolvesBitsAndDeviceStates()
    {
        PlcPlaybackEngine engine = CylinderEngine();

        PlcPlaybackFrame f0 = engine.FrameAt(0);
        Assert.Equal(0, f0.ScanIndex);
        Assert.True(f0.Bit("I0.1"));
        Assert.False(f0.Bit("Q0.0"));
        Assert.Equal("RETRACTED", f0.Device("cyl1")!.State);
        Assert.Equal(0f, f0.Device("cyl1")!.Position, 4);
        Assert.Equal("IDLE", f0.Device("cam1")!.State);

        // Retracted sensor drops at 110, extended sensor rises at 300: linear from 0 to 1 in between.
        PlcPlaybackFrame f200 = engine.FrameAt(200);
        PlcDeviceFrame cyl200 = f200.Device("cyl1")!;
        Assert.Equal("EXTENDING", cyl200.State);
        Assert.Equal(90f / 190f, cyl200.Position, 4);
        Assert.Equal(90, cyl200.StateElapsedMs, 3);
        Assert.True(f200.Bit("Q0.1"));
        Assert.True(f200.Bit("Q0.0"));
        Assert.False(f200.Bit("I0.1"));
        Assert.False(f200.Bit("I0.2"));
        Assert.False(f200.Bit("Q0.5"));

        PlcPlaybackFrame f310 = engine.FrameAt(310);
        Assert.Equal("EXTENDED", f310.Device("cyl1")!.State);
        Assert.Equal(1f, f310.Device("cyl1")!.Position, 4);
        Assert.Equal("BUSY", f310.Device("cam1")!.State);
        Assert.Equal(31, f310.ScanIndex);
        Assert.True(f310.Bit("I0.2"));
        Assert.False(f310.Bit("Q0.1"));
        Assert.True(f310.Bit("Q0.5"));

        PlcPlaybackFrame f510 = engine.FrameAt(510);
        Assert.Equal("PASS", f510.Device("cam1")!.State);
        Assert.True(f510.Bit("M20.1"));
        Assert.True(f510.Bit("Q0.3"));
        Assert.True(f510.Bit("Q0.2"));
        Assert.False(f510.Bit("Q0.5"));
        Assert.Equal(1f, f510.Device("cyl1")!.Position, 4);

        PlcPlaybackFrame f520 = engine.FrameAt(520);
        Assert.Equal("RETRACTING", f520.Device("cyl1")!.State);
        Assert.Equal(1f, f520.Device("cyl1")!.Position, 4);
        Assert.Equal("IDLE", f520.Device("cam1")!.State);
        Assert.False(f520.Bit("M20.1"));
        Assert.False(f520.Bit("I0.2"));

        // Retracts from 1 to 0 between 520 and 710.
        PlcPlaybackFrame f615 = engine.FrameAt(615);
        Assert.Equal(0.5f, f615.Device("cyl1")!.Position, 4);

        PlcPlaybackFrame f710 = engine.FrameAt(710);
        Assert.Equal("RETRACTED", f710.Device("cyl1")!.State);
        Assert.Equal(0f, f710.Device("cyl1")!.Position, 4);
        Assert.True(f710.Bit("I0.1"));
        Assert.False(f710.Bit("Q0.0"));
        Assert.False(f710.Bit("Q0.3"));
        Assert.False(f710.Bit("Q0.2"));
        Assert.Equal(71, f710.ScanIndex);
    }

    [Fact]
    public void FrameAt_ClampsToDurationAndScanIndexRange()
    {
        PlcPlaybackEngine engine = CylinderEngine();
        PlcPlaybackFrame end = engine.FrameAt(1000);
        Assert.Equal(1000, end.TimeMs);
        Assert.Equal(100, end.ScanIndex);
        Assert.Equal("RETRACTED", end.Device("cyl1")!.State);

        PlcPlaybackFrame beyond = engine.FrameAt(5000);
        Assert.Equal(1000, beyond.TimeMs);
        Assert.Equal(100, beyond.ScanIndex);

        PlcPlaybackFrame negative = engine.FrameAt(-50);
        Assert.Equal(0, negative.TimeMs);
        Assert.Equal(0, negative.ScanIndex);
    }

    [Fact]
    public void ConveyorRunElapsedTracksRunningSegmentsAndStopsReset()
    {
        var engine = new PlcPlaybackEngine(PlcTestData.ConveyorDocument(), PlcTestData.ConveyorResult());

        PlcPlaybackFrame f0 = engine.FrameAt(0);
        Assert.Equal("STOPPED", f0.Device("conv1")!.State);
        Assert.Equal(0, f0.Device("conv1")!.RunElapsedMs);

        PlcPlaybackFrame f65 = engine.FrameAt(65);
        Assert.Equal("RUNNING", f65.Device("conv1")!.State);
        Assert.Equal(5, f65.Device("conv1")!.RunElapsedMs, 3);
        Assert.True(f65.Bit("I0.1"));
        Assert.True(f65.Bit("Q0.0"));

        PlcPlaybackFrame f100 = engine.FrameAt(100);
        Assert.Equal(40, f100.Device("conv1")!.RunElapsedMs, 3);
        Assert.False(f100.Bit("I0.1"));

        PlcPlaybackFrame f455 = engine.FrameAt(455);
        Assert.Equal(395, f455.Device("conv1")!.RunElapsedMs, 3);
        Assert.True(f455.Bit("I0.1"));
        Assert.True(f455.Bit("Q0.1"));
        Assert.False(f455.Bit("Q0.0"));

        PlcPlaybackFrame f460 = engine.FrameAt(460);
        Assert.Equal("STOPPED", f460.Device("conv1")!.State);
        Assert.Equal(0, f460.Device("conv1")!.RunElapsedMs);
        Assert.False(f460.Bit("I0.1"));

        PlcPlaybackFrame f600 = engine.FrameAt(600);
        Assert.False(f600.Bit("Q0.1"));
        Assert.True(f600.Bit("I0.2"));
        Assert.Equal(new[] { "Q0.0", "Q0.1" }, engine.OutputAddresses.ToArray());
    }

    [Fact]
    public void StalledCylinderHoldsEstimatedPositionAndResumesLinearly()
    {
        var document = new PlcScenarioDocument("1.0", "stall", null, 400, 10,
            new PlcProgramDocument("p", null, new List<PlcRungDocument>()), null,
            new PlcPlantDocument(0, new List<PlcDeviceDocument>
            {
                new(Id: "cyl", Kind: "CYLINDER", ExtendOutput: "Q0.0", ExtendedInput: "I0.2", RetractedInput: "I0.1",
                    StrokeMs: 200)
            }));
        var result = new PlcRunResult("1.0", "stall", 400, 10, 41,
            new Dictionary<string, bool> { ["Q0.0"] = true },
            new Dictionary<string, bool> { ["I0.1"] = false, ["I0.2"] = true },
            new Dictionary<string, bool>(),
            new List<PlcTimerState>(), new List<PlcCounterState>(), new List<PlcOutputStats>(),
            new List<PlcPlantStat> { new("cyl", "CYLINDER", "EXTENDED", ExtendCount: 1) }, null,
            new List<PlcTraceEvent>
            {
                PlcTraceEvent.Text(0, "PLANT", "cyl", "RETRACTED"),
                PlcTraceEvent.Text(10, "PLANT", "cyl", "EXTENDING"),
                PlcTraceEvent.Text(120, "PLANT", "cyl", "STALLED"),
                PlcTraceEvent.Text(230, "PLANT", "cyl", "EXTENDING"),
                PlcTraceEvent.Text(310, "PLANT", "cyl", "EXTENDED")
            });
        var engine = new PlcPlaybackEngine(document, result);

        Assert.Equal(0.25f, engine.FrameAt(60).Device("cyl")!.Position, 4);
        Assert.Equal("EXTENDING", engine.FrameAt(60).Device("cyl")!.State);
        Assert.Equal(0.55f, engine.FrameAt(120).Device("cyl")!.Position, 4);
        Assert.Equal("STALLED", engine.FrameAt(200).Device("cyl")!.State);
        Assert.Equal(0.55f, engine.FrameAt(200).Device("cyl")!.Position, 4);
        Assert.Equal("EXTENDING", engine.FrameAt(270).Device("cyl")!.State);
        Assert.Equal(0.775f, engine.FrameAt(270).Device("cyl")!.Position, 4);
        Assert.Equal(1f, engine.FrameAt(310).Device("cyl")!.Position, 4);
        Assert.Equal("EXTENDED", engine.FrameAt(350).Device("cyl")!.State);
    }

    [Fact]
    public void DeviceWithoutTraceEventsUsesItsInitialState()
    {
        var document = new PlcScenarioDocument("1.0", "idle", null, 100, 10,
            new PlcProgramDocument("p", null, new List<PlcRungDocument>()), null,
            new PlcPlantDocument(null, new List<PlcDeviceDocument>
            {
                new(Id: "cyl", Kind: "CYLINDER", ExtendOutput: "Q0.0", ExtendedInput: "I0.2", RetractedInput: "I0.1",
                    StrokeMs: 100, InitialPosition: "EXTENDED"),
                new(Id: "cam", Kind: "VISION_STATION", TriggerOutput: "Q0.1", PassBit: "M0.0", NgBit: "M0.1",
                    InspectionMs: 10),
                new(Id: "conv", Kind: "CONVEYOR", RunOutput: "Q0.2", PartSensor: "I0.0", SpacingMs: 100, PresentMs: 10)
            }));
        var result = new PlcRunResult("1.0", "idle", 100, 10, 11, new Dictionary<string, bool>(),
            new Dictionary<string, bool>(), new Dictionary<string, bool>(), new List<PlcTimerState>(),
            new List<PlcCounterState>(), new List<PlcOutputStats>(), new List<PlcPlantStat>(), null,
            new List<PlcTraceEvent>());
        var engine = new PlcPlaybackEngine(document, result);

        PlcPlaybackFrame frame = engine.FrameAt(50);
        Assert.Equal("EXTENDED", frame.Device("cyl")!.State);
        Assert.Equal(1f, frame.Device("cyl")!.Position, 4);
        Assert.Equal("IDLE", frame.Device("cam")!.State);
        Assert.Equal("STOPPED", frame.Device("conv")!.State);
        Assert.Equal(0, frame.Device("conv")!.RunElapsedMs);
        Assert.False(frame.Bit("Q0.0"));
        Assert.False(frame.TryGetBit(null, out _));
        Assert.Null(frame.Device("missing"));
        Assert.Equal(new[] { "Q0.0", "Q0.1", "Q0.2" }, engine.OutputAddresses.ToArray());
    }
}
