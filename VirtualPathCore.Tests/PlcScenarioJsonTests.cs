using System;
using System.IO;
using System.Linq;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlcScenarioJsonTests
{
    private const string DocumentJson = """
        {
          "schemaVersion": "1.0",
          "name": "闭环：气缸伸出 → 视觉检测 → 分拣",
          "description": "demo",
          "scanCycleMs": 10,
          "durationMs": 1000,
          "program": { "id": "cylinder_vision_sort", "rungs": [ { "id": "r1" }, { "id": "r2" }, { "id": "r3" } ] },
          "events": [ { "atMs": 100, "kind": "PULSE_BIT", "address": "I0.0", "durationMs": 20 } ],
          "plant": {
            "seed": 42,
            "devices": [
              { "id": "cyl1", "kind": "CYLINDER", "extendOutput": "Q0.1", "retractOutput": "Q0.2",
                "extendedInput": "I0.2", "retractedInput": "I0.1", "strokeMs": 200, "retractMs": 200,
                "initialPosition": "RETRACTED" },
              { "id": "cam1", "kind": "VISION_STATION", "triggerOutput": "Q0.5", "passBit": "M20.1",
                "ngBit": "M20.2", "inspectionMs": 200, "passProbability": 1.0 },
              { "id": "conv1", "kind": "CONVEYOR", "runOutput": "Q0.0", "partSensor": "I0.3",
                "spacingMs": 200, "presentMs": 40, "offsetMs": 0 }
            ]
          }
        }
        """;

    private const string ResultJson = """
        {
          "schemaVersion": "1.0", "name": "inline", "durationMs": 100, "scanCycleMs": 10, "scanCount": 11,
          "outputs": { "Q0.0": false, "Q0.1": true },
          "inputs": { "I0.0": true },
          "memoryBits": { "M20.1": false },
          "dataBlocks": {},
          "timers": [ { "name": "T1", "kind": "TON", "outputAddress": "M10.2", "presetMs": 30, "elapsedMs": 0, "done": false } ],
          "counters": [ { "name": "C1", "outputAddress": "Q0.1", "preset": 3, "count": 2, "done": false } ],
          "outputStats": [ { "address": "Q0.1", "transitions": 2, "onMs": 50 } ],
          "plantStats": [ { "deviceId": "cyl1", "kind": "CYLINDER", "state": "RETRACTED",
                            "extendCount": 1, "retractCount": 1, "movingMs": 400, "stalledMs": 0 } ],
          "kpis": { "cylindersExtended": 1, "cylindersRetracted": 1, "cylinderMovingMs": 400, "cylinderStalledMs": 0,
                    "inspections": 0, "passed": 0, "rejected": 0, "visionBusyMs": 0, "partsDetected": 0, "conveyorRunningMs": 0 },
          "trace": [
            { "tMs": 0, "kind": "INPUT", "address": "I0.0", "value": true },
            { "tMs": 0, "kind": "PLANT", "address": "cyl1", "value": "RETRACTED" },
            { "tMs": 10, "kind": "DB", "address": "DB1.DBW0", "value": 7 }
          ]
        }
        """;

    [Fact]
    public void ParseDocument_ReadsEnvelopeProgramEventsAndPlantDevices()
    {
        PlcScenarioDocument doc = PlcScenarioJson.ParseDocument(DocumentJson);

        Assert.Equal("1.0", doc.SchemaVersion);
        Assert.Equal("闭环：气缸伸出 → 视觉检测 → 分拣", doc.Name);
        Assert.Equal(10, doc.ResolvedScanCycleMs);
        Assert.Equal(1000, doc.ResolvedDurationMs);
        Assert.Equal(3, doc.RungCount);
        Assert.Equal(1, doc.EventCount);
        Assert.Equal(42, doc.Plant!.Seed);
        Assert.Equal(3, doc.Devices.Count);

        PlcDeviceDocument cylinder = doc.Devices[0];
        Assert.True(cylinder.IsCylinder);
        Assert.Equal("Q0.1", cylinder.ExtendOutput);
        Assert.Equal("Q0.2", cylinder.RetractOutput);
        Assert.Equal("I0.2", cylinder.ExtendedInput);
        Assert.Equal("I0.1", cylinder.RetractedInput);
        Assert.Equal(200, cylinder.ResolvedStrokeMs);
        Assert.Equal(200, cylinder.ResolvedRetractMs);
        Assert.False(cylinder.StartsExtended);
        Assert.Equal(new[] { "Q0.1", "Q0.2", "I0.2", "I0.1" }, cylinder.AllAddresses().ToArray());

        PlcDeviceDocument vision = doc.Devices[1];
        Assert.True(vision.IsVisionStation);
        Assert.Equal("Q0.5", vision.TriggerOutput);
        Assert.Equal("M20.1", vision.PassBit);
        Assert.Equal("M20.2", vision.NgBit);
        Assert.Equal(200, vision.ResolvedInspectionMs);
        Assert.Equal(1.0, vision.ResolvedPassProbability);

        PlcDeviceDocument conveyor = doc.Devices[2];
        Assert.True(conveyor.IsConveyor);
        Assert.Equal(200, conveyor.ResolvedSpacingMs);
        Assert.Equal(40, conveyor.ResolvedPresentMs);
        Assert.Equal(0, conveyor.ResolvedOffsetMs);
    }

    [Fact]
    public void ParseDocument_AppliesDefaultsForOptionalFields()
    {
        PlcScenarioDocument doc = PlcScenarioJson.ParseDocument("""
            { "schemaVersion": "1.0", "name": "minimal", "durationMs": 100,
              "program": { "id": "p", "rungs": [] },
              "plant": { "devices": [ { "id": "c", "kind": "CONVEYOR", "runOutput": "Q0.0", "partSensor": "I0.0" } ] } }
            """);
        Assert.Equal(10, doc.ResolvedScanCycleMs);
        Assert.Equal(0, doc.EventCount);
        Assert.Null(doc.Plant!.Seed);
        PlcDeviceDocument device = doc.Devices.Single();
        Assert.Equal(1, device.ResolvedSpacingMs);
        Assert.Equal(0, device.ResolvedOffsetMs);
        Assert.Equal(1.0, device.ResolvedPassProbability);
        Assert.False(device.StartsExtended);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ not json")]
    [InlineData("[]")]
    public void ParseDocument_RejectsMalformedJson(string json)
    {
        Assert.Throws<InvalidDataException>(() => PlcScenarioJson.ParseDocument(json));
    }

    [Fact]
    public void ParseExamples_ReadsSummaries()
    {
        var examples = PlcScenarioJson.ParseExamples("""
            [
              { "id": "closed-loop-cylinder-sort", "name": "闭环气缸", "description": "demo", "durationMs": 1000,
                "scanCycleMs": 10, "rungCount": 13, "eventCount": 1 },
              { "id": "counter-batch", "name": "计数" }
            ]
            """);
        Assert.Equal(2, examples.Count);
        Assert.Equal("closed-loop-cylinder-sort", examples[0].Id);
        Assert.Equal("闭环气缸", examples[0].Name);
        Assert.Equal(1000, examples[0].DurationMs);
        Assert.Equal(10, examples[0].ScanCycleMs);
        Assert.Equal(13, examples[0].RungCount);
        Assert.Equal(1, examples[0].EventCount);
        Assert.Equal("counter-batch", examples[1].Id);
        Assert.Equal(10, examples[1].ScanCycleMs);
        Assert.Equal(0, examples[1].RungCount);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{}")]
    [InlineData("[nope")]
    public void ParseExamples_RejectsMalformedJson(string json)
    {
        Assert.Throws<InvalidDataException>(() => PlcScenarioJson.ParseExamples(json));
    }

    [Fact]
    public void ParseRunResult_ReadsBitsTimersCountersStatsKpisAndTypedTraceValues()
    {
        PlcRunResult result = PlcScenarioJson.ParseRunResult(ResultJson);

        Assert.Equal("1.0", result.SchemaVersion);
        Assert.Equal("inline", result.Name);
        Assert.Equal(100, result.DurationMs);
        Assert.Equal(10, result.ScanCycleMs);
        Assert.Equal(11, result.ScanCount);

        Assert.False(result.Outputs["Q0.0"]);
        Assert.True(result.Outputs["Q0.1"]);
        Assert.True(result.Inputs["I0.0"]);
        Assert.False(result.MemoryBits["M20.1"]);

        PlcTimerState timer = Assert.Single(result.Timers);
        Assert.Equal("T1", timer.Name);
        Assert.Equal("TON", timer.Kind);
        Assert.Equal("M10.2", timer.OutputAddress);
        Assert.Equal(30, timer.PresetMs);
        Assert.False(timer.Done);

        PlcCounterState counter = Assert.Single(result.Counters);
        Assert.Equal("C1", counter.Name);
        Assert.Equal(3, counter.Preset);
        Assert.Null(counter.ResetAddress);
        Assert.Equal(2, counter.Count);

        PlcOutputStats stats = Assert.Single(result.OutputStats);
        Assert.Equal("Q0.1", stats.Address);
        Assert.Equal(2, stats.Transitions);
        Assert.Equal(50, stats.OnMs);

        Assert.True(result.HasPlant);
        PlcPlantStat cylinder = Assert.Single(result.PlantStats);
        Assert.Equal("cyl1", cylinder.DeviceId);
        Assert.Equal("CYLINDER", cylinder.Kind);
        Assert.Equal("RETRACTED", cylinder.State);
        Assert.Equal(1, cylinder.ExtendCount);
        Assert.Equal(400, cylinder.MovingMs);
        Assert.Null(cylinder.Inspections);

        Assert.NotNull(result.Kpis);
        Assert.Equal(1, result.Kpis!.CylindersExtended);
        Assert.Null(result.Kpis.YieldRate);

        Assert.Equal(3, result.Trace.Count);
        Assert.Equal(PlcTraceValueKind.Bit, result.Trace[0].ValueKind);
        Assert.True(result.Trace[0].BoolValue);
        Assert.Equal("true", result.Trace[0].ValueText);
        Assert.Equal(PlcTraceValueKind.Text, result.Trace[1].ValueKind);
        Assert.Equal("RETRACTED", result.Trace[1].TextValue);
        Assert.Equal(PlcTraceValueKind.Number, result.Trace[2].ValueKind);
        Assert.Equal(7, result.Trace[2].NumberValue);
        Assert.Equal("7", result.Trace[2].ValueText);
    }

    [Fact]
    public void ParseRunResult_WithoutPlantLeavesStatsAndKpisEmpty()
    {
        PlcRunResult result = PlcScenarioJson.ParseRunResult("""
            { "schemaVersion": "1.0", "name": "open-loop", "durationMs": 100, "scanCycleMs": 10, "scanCount": 11,
              "outputs": {}, "inputs": {}, "memoryBits": {}, "outputStats": [], "trace": [] }
            """);
        Assert.False(result.HasPlant);
        Assert.Empty(result.PlantStats);
        Assert.Null(result.Kpis);
        Assert.Empty(result.Trace);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{ broken")]
    public void ParseRunResult_RejectsMalformedJson(string json)
    {
        Assert.Throws<InvalidDataException>(() => PlcScenarioJson.ParseRunResult(json));
    }
}
