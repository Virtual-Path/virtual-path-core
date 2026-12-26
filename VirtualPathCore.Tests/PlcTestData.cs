using System.Collections.Generic;
using System.Linq;
using VirtualPathCore.Models.Plc;

namespace VirtualPathCore.Tests;

/// <summary>Shared fixtures for PLC playback / scene / client tests (mirrors the sim closed-loop examples).</summary>
internal static class PlcTestData
{
    public static PlcScenarioDocument ClosedLoopCylinderDocument() => new(
        SchemaVersion: "1.0",
        Name: "闭环：气缸伸出 → 视觉检测 → 分拣",
        Description: "test fixture",
        DurationMs: 1000,
        ScanCycleMs: 10,
        Program: new PlcProgramDocument("cylinder_vision_sort", "气缸视觉分拣",
            Enumerable.Range(0, 13).Select(i => new PlcRungDocument($"r{i}", null)).ToList()),
        Events: new List<PlcEventDocument> { new(100, "PULSE_BIT", "I0.0") },
        Plant: new PlcPlantDocument(42, new List<PlcDeviceDocument>
        {
            new(Id: "cyl1", Kind: "CYLINDER", ExtendOutput: "Q0.1", RetractOutput: "Q0.2", ExtendedInput: "I0.2",
                RetractedInput: "I0.1", StrokeMs: 200, RetractMs: 200, InitialPosition: "RETRACTED"),
            new(Id: "cam1", Kind: "VISION_STATION", TriggerOutput: "Q0.5", PassBit: "M20.1", NgBit: "M20.2",
                InspectionMs: 200, PassProbability: 1.0)
        }));

    public static PlcRunResult ClosedLoopCylinderResult()
    {
        var outputs = new Dictionary<string, bool>
        {
            ["Q0.0"] = false, ["Q0.1"] = false, ["Q0.2"] = false,
            ["Q0.3"] = false, ["Q0.4"] = false, ["Q0.5"] = false
        };
        var inputs = new Dictionary<string, bool> { ["I0.0"] = false, ["I0.1"] = true, ["I0.2"] = false };
        var memory = new Dictionary<string, bool> { ["M20.1"] = false, ["M20.2"] = false };
        var trace = new List<PlcTraceEvent>
        {
            PlcTraceEvent.Bit(0, "INPUT", "I0.1", true),
            PlcTraceEvent.Text(0, "PLANT", "cyl1", "RETRACTED"),
            PlcTraceEvent.Text(0, "PLANT", "cam1", "IDLE"),
            PlcTraceEvent.Bit(100, "INPUT", "I0.0", true),
            PlcTraceEvent.Bit(100, "OUTPUT", "Q0.0", true),
            PlcTraceEvent.Bit(100, "OUTPUT", "Q0.1", true),
            PlcTraceEvent.Bit(110, "INPUT", "I0.1", false),
            PlcTraceEvent.Text(110, "PLANT", "cyl1", "EXTENDING"),
            PlcTraceEvent.Bit(120, "INPUT", "I0.0", false),
            PlcTraceEvent.Bit(300, "INPUT", "I0.2", true),
            PlcTraceEvent.Text(300, "PLANT", "cyl1", "EXTENDED"),
            PlcTraceEvent.Bit(300, "OUTPUT", "Q0.1", false),
            PlcTraceEvent.Bit(300, "OUTPUT", "Q0.5", true),
            PlcTraceEvent.Text(310, "PLANT", "cam1", "BUSY"),
            PlcTraceEvent.Bit(510, "MEMORY", "M20.1", true),
            PlcTraceEvent.Text(510, "PLANT", "cam1", "PASS"),
            PlcTraceEvent.Bit(510, "OUTPUT", "Q0.5", false),
            PlcTraceEvent.Bit(510, "OUTPUT", "Q0.3", true),
            PlcTraceEvent.Bit(510, "OUTPUT", "Q0.2", true),
            PlcTraceEvent.Bit(520, "INPUT", "I0.2", false),
            PlcTraceEvent.Text(520, "PLANT", "cyl1", "RETRACTING"),
            PlcTraceEvent.Bit(520, "MEMORY", "M20.1", false),
            PlcTraceEvent.Text(520, "PLANT", "cam1", "IDLE"),
            PlcTraceEvent.Bit(710, "INPUT", "I0.1", true),
            PlcTraceEvent.Text(710, "PLANT", "cyl1", "RETRACTED"),
            PlcTraceEvent.Bit(710, "OUTPUT", "Q0.3", false),
            PlcTraceEvent.Bit(710, "OUTPUT", "Q0.0", false),
            PlcTraceEvent.Bit(710, "OUTPUT", "Q0.2", false)
        };
        var outputStats = new List<PlcOutputStats>
        {
            new("Q0.0", 2, 610), new("Q0.1", 2, 200), new("Q0.2", 2, 200),
            new("Q0.3", 2, 200), new("Q0.4", 0, 0), new("Q0.5", 2, 210)
        };
        var plantStats = new List<PlcPlantStat>
        {
            new("cyl1", "CYLINDER", "RETRACTED", ExtendCount: 1, RetractCount: 1, MovingMs: 400, StalledMs: 0),
            new("cam1", "VISION_STATION", "IDLE", Inspections: 1, PassCount: 1, NgCount: 0, YieldRate: 1.0, BusyMs: 200)
        };
        var kpis = new PlcKpis(1, 1, 400, 0, 1, 1, 0, 1.0, 200, 0, 0);
        return new PlcRunResult("1.0", "闭环：气缸伸出 → 视觉检测 → 分拣", 1000, 10, 101, outputs, inputs,
            memory, new List<PlcTimerState>(), new List<PlcCounterState>(), outputStats, plantStats, kpis, trace);
    }

    public static PlcScenarioDocument ConveyorDocument() => new(
        SchemaVersion: "1.0",
        Name: "闭环：输送带计数 → 满 3 件停机",
        Description: "test fixture",
        DurationMs: 700,
        ScanCycleMs: 10,
        Program: new PlcProgramDocument("conveyor_batch", "输送带批次计数",
            Enumerable.Range(0, 3).Select(i => new PlcRungDocument($"r{i}", null)).ToList()),
        Events: new List<PlcEventDocument> { new(50, "PULSE_BIT", "I0.0"), new(600, "PULSE_BIT", "I0.2") },
        Plant: new PlcPlantDocument(1, new List<PlcDeviceDocument>
        {
            new(Id: "conv1", Kind: "CONVEYOR", RunOutput: "Q0.0", PartSensor: "I0.1", SpacingMs: 200,
                PresentMs: 40, OffsetMs: 0)
        }));

    public static PlcRunResult ConveyorResult()
    {
        var outputs = new Dictionary<string, bool> { ["Q0.0"] = false, ["Q0.1"] = false };
        var inputs = new Dictionary<string, bool> { ["I0.0"] = false, ["I0.1"] = false, ["I0.2"] = false };
        var trace = new List<PlcTraceEvent>
        {
            PlcTraceEvent.Text(0, "PLANT", "conv1", "STOPPED"),
            PlcTraceEvent.Bit(50, "INPUT", "I0.0", true),
            PlcTraceEvent.Bit(50, "OUTPUT", "Q0.0", true),
            PlcTraceEvent.Text(60, "PLANT", "conv1", "RUNNING"),
            PlcTraceEvent.Bit(60, "INPUT", "I0.1", true),
            PlcTraceEvent.Bit(70, "INPUT", "I0.0", false),
            PlcTraceEvent.Bit(90, "INPUT", "I0.1", false),
            PlcTraceEvent.Bit(250, "INPUT", "I0.1", true),
            PlcTraceEvent.Bit(290, "INPUT", "I0.1", false),
            PlcTraceEvent.Bit(450, "INPUT", "I0.1", true),
            PlcTraceEvent.Bit(450, "OUTPUT", "Q0.1", true),
            PlcTraceEvent.Bit(450, "OUTPUT", "Q0.0", false),
            PlcTraceEvent.Bit(460, "INPUT", "I0.1", false),
            PlcTraceEvent.Text(460, "PLANT", "conv1", "STOPPED"),
            PlcTraceEvent.Bit(600, "INPUT", "I0.2", true),
            PlcTraceEvent.Bit(600, "OUTPUT", "Q0.1", false),
            PlcTraceEvent.Bit(620, "INPUT", "I0.2", false)
        };
        var outputStats = new List<PlcOutputStats> { new("Q0.0", 2, 400), new("Q0.1", 2, 150) };
        var counters = new List<PlcCounterState> { new("C_Parts", "Q0.1", 3, "I0.2", 0, false) };
        var plantStats = new List<PlcPlantStat>
        {
            new("conv1", "CONVEYOR", "STOPPED", PartsDetected: 3, RunningMs: 400)
        };
        var kpis = new PlcKpis(PartsDetected: 3, ConveyorRunningMs: 400);
        return new PlcRunResult("1.0", "闭环：输送带计数 → 满 3 件停机", 700, 10, 71, outputs, inputs,
            new Dictionary<string, bool>(), new List<PlcTimerState>(), counters, outputStats, plantStats, kpis, trace);
    }
}
