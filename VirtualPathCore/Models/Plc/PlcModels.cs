using System;
using System.Collections.Generic;
using System.Globalization;

namespace VirtualPathCore.Models.Plc;

/// <summary>Listing entry of a built-in PLC scenario returned by <c>GET /api/v1/plc/examples</c>.</summary>
public sealed record PlcExampleSummary(
    string Id,
    string Name,
    string Description,
    double DurationMs,
    double ScanCycleMs,
    int RungCount,
    int EventCount);

/// <summary>PLC scenario v1 document as served by <c>GET /api/v1/plc/examples/{id}</c> (subset used for 3D replay).</summary>
public sealed record PlcScenarioDocument(
    string? SchemaVersion,
    string? Name,
    string? Description,
    double? DurationMs,
    double? ScanCycleMs,
    PlcProgramDocument? Program,
    List<PlcEventDocument>? Events,
    PlcPlantDocument? Plant)
{
    public double ResolvedScanCycleMs => ScanCycleMs is > 0 ? ScanCycleMs!.Value : 10.0;

    public double ResolvedDurationMs => DurationMs is > 0 ? DurationMs!.Value : 0.0;

    public IReadOnlyList<PlcDeviceDocument> Devices =>
        Plant?.Devices ?? (IReadOnlyList<PlcDeviceDocument>)Array.Empty<PlcDeviceDocument>();

    public int RungCount => Program?.RungCount ?? 0;

    public int EventCount => Events?.Count ?? 0;
}

/// <summary>Ladder program (rungs are counted only; contacts/timers remain on the sim side).</summary>
public sealed record PlcProgramDocument(string? Id, string? Name, List<PlcRungDocument>? Rungs)
{
    public int RungCount => Rungs?.Count ?? 0;
}

/// <summary>One ladder rung (id / comment are rendered in the simulator; Core only needs the count).</summary>
public sealed record PlcRungDocument(string? Id, string? Comment);

/// <summary>One timed stimulus (button pulse, reset, memory/DB write).</summary>
public sealed record PlcEventDocument(double? AtMs, string? Kind, string? Address);

/// <summary>Closed-loop plant block of a PLC scenario.</summary>
public sealed record PlcPlantDocument(int? Seed, List<PlcDeviceDocument>? Devices);

/// <summary>
/// One closed-loop plant device, flat kind-discriminated exactly like the sim-side contract
/// (<c>CYLINDER</c>, <c>VISION_STATION</c>, <c>CONVEYOR</c>).
/// </summary>
public sealed record PlcDeviceDocument(
    string? Id = null,
    string? Kind = null,
    string? ExtendOutput = null,
    string? RetractOutput = null,
    string? ExtendedInput = null,
    string? RetractedInput = null,
    double? StrokeMs = null,
    double? RetractMs = null,
    double? StrokeJitterMs = null,
    string? InitialPosition = null,
    string? TriggerOutput = null,
    string? PassBit = null,
    string? NgBit = null,
    double? InspectionMs = null,
    double? InspectionJitterMs = null,
    double? PassProbability = null,
    string? RunOutput = null,
    string? PartSensor = null,
    double? SpacingMs = null,
    double? PresentMs = null,
    double? OffsetMs = null)
{
    public const string KindCylinder = "CYLINDER";
    public const string KindVisionStation = "VISION_STATION";
    public const string KindConveyor = "CONVEYOR";

    public bool IsCylinder => string.Equals(Kind, KindCylinder, StringComparison.OrdinalIgnoreCase);
    public bool IsVisionStation => string.Equals(Kind, KindVisionStation, StringComparison.OrdinalIgnoreCase);
    public bool IsConveyor => string.Equals(Kind, KindConveyor, StringComparison.OrdinalIgnoreCase);

    public double ResolvedStrokeMs => Math.Max(1.0, StrokeMs ?? 1.0);
    public double ResolvedRetractMs => Math.Max(1.0, RetractMs ?? StrokeMs ?? 1.0);
    public double ResolvedInspectionMs => Math.Max(0.0, InspectionMs ?? 0.0);
    public double ResolvedPassProbability => Math.Clamp(PassProbability ?? 1.0, 0.0, 1.0);
    public double ResolvedSpacingMs => Math.Max(1.0, SpacingMs ?? 1.0);
    public double ResolvedPresentMs => Math.Clamp(PresentMs ?? 12.0, 0.0, ResolvedSpacingMs);
    public double ResolvedOffsetMs => Math.Clamp(OffsetMs ?? 0.0, 0.0, Math.Max(0.0, ResolvedSpacingMs - 1.0));

    public bool StartsExtended => string.Equals(InitialPosition, "EXTENDED", StringComparison.OrdinalIgnoreCase);

    /// <summary>Every PLC bit address read or written by this device.</summary>
    public IEnumerable<string> AllAddresses()
    {
        foreach (string? address in new[]
                 {
                     ExtendOutput, RetractOutput, ExtendedInput, RetractedInput, TriggerOutput, PassBit, NgBit,
                     RunOutput, PartSensor
                 })
        {
            if (!string.IsNullOrWhiteSpace(address))
                yield return address!.Trim();
        }
    }
}

/// <summary>Kind of a PLC trace value (bit, plant state text or number).</summary>
public enum PlcTraceValueKind
{
    None,
    Bit,
    Text,
    Number
}

/// <summary>One change trace entry returned by <c>POST /api/v1/plc/scenarios/run</c>.</summary>
public sealed record PlcTraceEvent(
    double TMs,
    string Kind,
    string Address,
    PlcTraceValueKind ValueKind,
    bool BoolValue,
    string? TextValue,
    double NumberValue)
{
    public static PlcTraceEvent Bit(double tMs, string kind, string address, bool value)
        => new(tMs, kind, address, PlcTraceValueKind.Bit, value, null, 0.0);

    public static PlcTraceEvent Text(double tMs, string kind, string address, string text)
        => new(tMs, kind, address, PlcTraceValueKind.Text, false, text ?? "", 0.0);

    public static PlcTraceEvent Number(double tMs, string kind, string address, double value)
        => new(tMs, kind, address, PlcTraceValueKind.Number, false, null, value);

    public string ValueText => ValueKind switch
    {
        PlcTraceValueKind.Bit => BoolValue ? "true" : "false",
        PlcTraceValueKind.Text => TextValue ?? "",
        PlcTraceValueKind.Number => NumberValue.ToString("0.###", CultureInfo.InvariantCulture),
        _ => ""
    };
}

/// <summary>Final state of a <c>TON</c> / <c>TOF</c> timer instance.</summary>
public sealed record PlcTimerState(
    string Name,
    string Kind,
    string OutputAddress,
    double PresetMs,
    double ElapsedMs,
    bool Done);

/// <summary>Final state of a <c>CTU</c> up-counter instance.</summary>
public sealed record PlcCounterState(
    string Name,
    string OutputAddress,
    int Preset,
    string? ResetAddress,
    int Count,
    bool Done);

/// <summary>Per-output transition count and total on-time.</summary>
public sealed record PlcOutputStats(string Address, int Transitions, double OnMs);

/// <summary>Per-device final state and statistics of the closed-loop plant.</summary>
public sealed record PlcPlantStat(
    string DeviceId,
    string Kind,
    string State,
    int? ExtendCount = null,
    int? RetractCount = null,
    double? MovingMs = null,
    double? StalledMs = null,
    int? Inspections = null,
    int? PassCount = null,
    int? NgCount = null,
    double? YieldRate = null,
    double? BusyMs = null,
    int? PartsDetected = null,
    double? RunningMs = null);

/// <summary>Aggregate KPIs of a closed-loop PLC run.</summary>
public sealed record PlcKpis(
    int CylindersExtended = 0,
    int CylindersRetracted = 0,
    double CylinderMovingMs = 0,
    double CylinderStalledMs = 0,
    int Inspections = 0,
    int Passed = 0,
    int Rejected = 0,
    double? YieldRate = null,
    double VisionBusyMs = 0,
    int PartsDetected = 0,
    double ConveyorRunningMs = 0);

/// <summary>Result of <c>POST /api/v1/plc/scenarios/run</c>.</summary>
public sealed record PlcRunResult(
    string SchemaVersion,
    string Name,
    double DurationMs,
    double ScanCycleMs,
    int ScanCount,
    IReadOnlyDictionary<string, bool> Outputs,
    IReadOnlyDictionary<string, bool> Inputs,
    IReadOnlyDictionary<string, bool> MemoryBits,
    IReadOnlyList<PlcTimerState> Timers,
    IReadOnlyList<PlcCounterState> Counters,
    IReadOnlyList<PlcOutputStats> OutputStats,
    IReadOnlyList<PlcPlantStat> PlantStats,
    PlcKpis? Kpis,
    IReadOnlyList<PlcTraceEvent> Trace)
{
    public bool HasPlant => PlantStats.Count > 0;
}

/// <summary>Scenario document together with its run result (one <c>Run Example</c> round trip).</summary>
public sealed record PlcExampleRun(PlcScenarioDocument Document, PlcRunResult Result);
