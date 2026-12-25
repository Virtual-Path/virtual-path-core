using System;
using System.Collections.Generic;

namespace VirtualPathCore.Models.Playback;

/// <summary>Machine states defined by the SimEvent v1 contract (<c>machine.state</c> events).</summary>
public enum PlaybackMachineState
{
    Idle = 0,
    Setup,
    Processing,
    Blocked,
    Starved,
    Down
}

/// <summary>SimEvent v1 <c>type</c> values.</summary>
public static class SimEventTypes
{
    public const string JobArrive = "job.arrive";
    public const string JobStart = "job.start";
    public const string JobFinish = "job.finish";
    public const string MachineState = "machine.state";
    public const string BufferPush = "buffer.push";
    public const string BufferPop = "buffer.pop";
    public const string OrderDone = "order.done";
    public const string ShiftChange = "shift.change";
}

/// <summary>SimEvent v1 <c>entityType</c> values.</summary>
public static class SimEventEntityTypes
{
    public const string Job = "job";
    public const string Machine = "machine";
    public const string Buffer = "buffer";
    public const string Order = "order";
    public const string Shift = "shift";
}

/// <summary>
/// Typed view of the free-form SimEvent v1 <c>data</c> payload. Only the fields the simulation kernel
/// emits are promoted to typed properties; any other key is preserved (stringified) in <see cref="Extra"/>.
/// The object is null when the event has no <c>data</c> payload, keeping memory usage low for large logs.
/// </summary>
public sealed class SimEventData
{
    public string? JobId { get; init; }
    public double? Occupancy { get; init; }
    public double? Capacity { get; init; }
    public double? Unit { get; init; }
    public double? Visit { get; init; }
    public bool? Scrapped { get; init; }
    public double? CycleTime { get; init; }
    public double? Produced { get; init; }
    public double? Scrap { get; init; }
    public double? DueAt { get; init; }
    public bool? OnTime { get; init; }
    public string? Reason { get; init; }
    public string? State { get; init; }

    /// <summary>Unrecognised payload entries as invariant strings, or null when every key was recognised.</summary>
    public IReadOnlyDictionary<string, string>? Extra { get; init; }
}

/// <summary>
/// One SimEvent v1 event (<c>contracts/schemas/sim-event.v1.schema.json</c>). Time <see cref="T"/> is in
/// simulation seconds. The record is immutable; the parser interns repeated low-cardinality strings
/// (event type, entity type, state, station / order / product ids) so 200k+ event logs stay compact.
/// </summary>
public sealed record SimEvent(
    double T,
    string Type,
    string EntityId,
    string EntityType,
    string? State = null,
    string? OrderId = null,
    string? ProductId = null,
    string? StationId = null,
    SimEventData? Data = null)
{
    public bool IsMachineState => string.Equals(Type, SimEventTypes.MachineState, StringComparison.Ordinal);

    /// <summary>Parse a SimEvent <c>state</c> string; unknown or missing values fall back to <see cref="PlaybackMachineState.Idle"/>.</summary>
    public static PlaybackMachineState ParseState(string? state) => state switch
    {
        "setup" => PlaybackMachineState.Setup,
        "processing" => PlaybackMachineState.Processing,
        "blocked" => PlaybackMachineState.Blocked,
        "starved" => PlaybackMachineState.Starved,
        "down" => PlaybackMachineState.Down,
        _ => PlaybackMachineState.Idle
    };

    /// <summary>Lower-case schema token for a machine state (<c>idle</c>, <c>processing</c>, ...).</summary>
    public static string StateToken(PlaybackMachineState state) => state switch
    {
        PlaybackMachineState.Setup => "setup",
        PlaybackMachineState.Processing => "processing",
        PlaybackMachineState.Blocked => "blocked",
        PlaybackMachineState.Starved => "starved",
        PlaybackMachineState.Down => "down",
        _ => "idle"
    };
}
