using System;
using System.Collections.Generic;
using System.Linq;
using VirtualPathCore.Models.Plc;

namespace VirtualPathCore.Services;

/// <summary>Per-device playback state at one instant of a PLC run.</summary>
public sealed class PlcDeviceFrame
{
    public string DeviceId { get; init; } = "";
    public string Kind { get; init; } = "";
    public string State { get; init; } = "";
    public double StateElapsedMs { get; init; }
    /// <summary>Cylinder rod position: 0 = retracted, 1 = extended (interpolated between trace transitions).</summary>
    public float Position { get; init; }
    /// <summary>Conveyor run elapsed time in ms at this instant (0 while stopped).</summary>
    public double RunElapsedMs { get; init; }
}

/// <summary>Everything the 3D scene and HUD need at one playback time.</summary>
public sealed class PlcPlaybackFrame
{
    public double TimeMs { get; init; }
    public int ScanIndex { get; init; }
    public IReadOnlyDictionary<string, bool> Bits { get; init; } = new Dictionary<string, bool>();
    public IReadOnlyList<PlcDeviceFrame> Devices { get; init; } = Array.Empty<PlcDeviceFrame>();
    public IReadOnlyList<string> OutputAddresses { get; init; } = Array.Empty<string>();

    /// <summary>Current value of a PLC bit address (for example <c>Q0.1</c>, <c>I0.2</c>, <c>M20.1</c>); unknown bits are off.</summary>
    public bool TryGetBit(string? address, out bool value)
    {
        if (!string.IsNullOrWhiteSpace(address))
            return Bits.TryGetValue(address.Trim(), out value);
        value = false;
        return false;
    }

    public bool Bit(string? address) => TryGetBit(address, out bool value) && value;

    public PlcDeviceFrame? Device(string? deviceId)
        => string.IsNullOrEmpty(deviceId) ? null : Devices.FirstOrDefault(d => string.Equals(d.DeviceId, deviceId, StringComparison.Ordinal));
}

/// <summary>
/// Deterministic playback timeline for a PLC run: turns the sim trace into continuous 3D-ready state:
/// bit values over time, plant device states, interpolated cylinder rod position and conveyor run time.
/// UI-free and fully testable headless.
/// </summary>
public sealed class PlcPlaybackEngine
{
    private sealed class BitTrack
    {
        private readonly List<(double T, bool Value)> _changes = new();

        public void Add(double t, bool value)
        {
            if (_changes.Count > 0 && Math.Abs(_changes[^1].T - t) < 1e-9)
                _changes[^1] = (t, value);
            else
                _changes.Add((t, value));
        }

        public bool ValueAt(double t)
        {
            int lo = 0, hi = _changes.Count - 1, found = -1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (_changes[mid].T <= t + 1e-9) { found = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return found >= 0 && _changes[found].Value;
        }
    }

    private sealed class StateTrack
    {
        public string InitialState = "";
        public List<(double T, string State)> Events { get; } = new();

        public string StateAt(double t, out double stateStartMs)
        {
            double start = 0;
            string state = InitialState;
            for (int i = Events.Count - 1; i >= 0; i--)
            {
                if (Events[i].T <= t + 1e-9)
                {
                    start = Events[i].T;
                    state = Events[i].State;
                    break;
                }
            }
            stateStartMs = start;
            return state;
        }
    }

    private readonly List<PlcDeviceDocument> _devices;
    private readonly Dictionary<string, BitTrack> _bitTracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, StateTrack> _stateTracks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(double T, float Pos)>> _cylinderKeys = new(StringComparer.Ordinal);
    private readonly List<string> _bitAddresses = new();

    public PlcScenarioDocument Document { get; }
    public PlcRunResult Result { get; }
    public double DurationMs { get; }
    public double ScanCycleMs { get; }
    public int ScanCount { get; }
    public IReadOnlyList<string> OutputAddresses { get; }
    public IReadOnlyList<PlcDeviceDocument> Devices => _devices;

    public PlcPlaybackEngine(PlcScenarioDocument document, PlcRunResult result)
    {
        Document = document ?? throw new ArgumentNullException(nameof(document));
        Result = result ?? throw new ArgumentNullException(nameof(result));
        DurationMs = result.DurationMs > 0 ? result.DurationMs : document.ResolvedDurationMs;
        ScanCycleMs = result.ScanCycleMs > 0 ? result.ScanCycleMs : document.ResolvedScanCycleMs;
        ScanCount = result.ScanCount > 0 ? result.ScanCount : (int)Math.Floor(DurationMs / ScanCycleMs) + 1;
        _devices = document.Devices.Where(d => !string.IsNullOrWhiteSpace(d.Id)).ToList();

        var outputAddresses = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string address in result.Outputs.Keys)
            outputAddresses.Add(address);
        foreach (PlcDeviceDocument device in _devices)
        {
            AddIfPresent(outputAddresses, device.ExtendOutput);
            AddIfPresent(outputAddresses, device.RetractOutput);
            AddIfPresent(outputAddresses, device.TriggerOutput);
            AddIfPresent(outputAddresses, device.RunOutput);
        }
        OutputAddresses = outputAddresses.ToList();

        var bitAddresses = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string address in result.Outputs.Keys) bitAddresses.Add(address);
        foreach (string address in result.Inputs.Keys) bitAddresses.Add(address);
        foreach (string address in result.MemoryBits.Keys) bitAddresses.Add(address);
        foreach (PlcTraceEvent entry in result.Trace)
        {
            if (entry.ValueKind != PlcTraceValueKind.Bit || string.IsNullOrWhiteSpace(entry.Address))
                continue;
            bitAddresses.Add(entry.Address);
            GetOrAddTrack(entry.Address).Add(entry.TMs, entry.BoolValue);
        }
        foreach (PlcDeviceDocument device in _devices)
        {
            foreach (string address in device.AllAddresses())
                bitAddresses.Add(address);
        }
        _bitAddresses = bitAddresses.ToList();

        foreach (PlcDeviceDocument device in _devices)
        {
            string id = device.Id!;
            var track = new StateTrack { InitialState = InitialStateFor(device) };
            foreach (PlcTraceEvent entry in result.Trace)
            {
                if (entry.ValueKind == PlcTraceValueKind.Text
                    && string.Equals(entry.Kind, "PLANT", StringComparison.OrdinalIgnoreCase)
                    && string.Equals(entry.Address, id, StringComparison.Ordinal))
                {
                    track.Events.Add((entry.TMs, entry.TextValue ?? ""));
                }
            }
            // Stable order by time; the sim trace is already ordered but keep it explicit.
            track.Events.Sort((a, b) => a.T.CompareTo(b.T));
            if (track.Events.Count == 0 || track.Events[0].T > 1e-9)
                track.Events.Insert(0, (0.0, track.InitialState));
            _stateTracks[id] = track;
            if (device.IsCylinder)
                _cylinderKeys[id] = BuildCylinderKeyframes(device, track.Events);
        }
    }

    /// <summary>Computes the playback frame at <paramref name="timeMs"/> (clamped to the configured duration).</summary>
    public PlcPlaybackFrame FrameAt(double timeMs)
    {
        double t = Math.Clamp(timeMs, 0.0, DurationMs);
        var bits = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (string address in _bitAddresses)
            bits[address] = _bitTracks.TryGetValue(address, out BitTrack? track) && track.ValueAt(t);

        var devices = new List<PlcDeviceFrame>(_devices.Count);
        foreach (PlcDeviceDocument device in _devices)
        {
            string id = device.Id!;
            if (!_stateTracks.TryGetValue(id, out StateTrack? track))
                continue;
            string state = track.StateAt(t, out double stateStart);
            float position = 0f;
            double runElapsed = 0;
            if (device.IsCylinder)
            {
                if (_cylinderKeys.TryGetValue(id, out var keys))
                    position = EvaluatePosition(keys, t);
            }
            else if (device.IsConveyor && string.Equals(state, "RUNNING", StringComparison.Ordinal))
            {
                runElapsed = Math.Max(0.0, t - stateStart);
            }
            devices.Add(new PlcDeviceFrame
            {
                DeviceId = id,
                Kind = device.Kind ?? "",
                State = state,
                StateElapsedMs = Math.Max(0.0, t - stateStart),
                Position = position,
                RunElapsedMs = runElapsed
            });
        }

        int scanIndex = (int)Math.Floor((t + 1e-6) / Math.Max(1e-6, ScanCycleMs));
        scanIndex = Math.Clamp(scanIndex, 0, Math.Max(0, ScanCount - 1));
        return new PlcPlaybackFrame
        {
            TimeMs = t,
            ScanIndex = scanIndex,
            Bits = bits,
            Devices = devices,
            OutputAddresses = OutputAddresses
        };
    }

    /// <summary>Maps a plant device to the state it starts in before its first trace entry.</summary>
    public static string InitialStateFor(PlcDeviceDocument device)
    {
        if (device.IsCylinder)
            return device.StartsExtended ? "EXTENDED" : "RETRACTED";
        if (device.IsVisionStation)
            return "IDLE";
        if (device.IsConveyor)
            return "STOPPED";
        return "";
    }

    private BitTrack GetOrAddTrack(string address)
    {
        if (!_bitTracks.TryGetValue(address, out BitTrack? track))
        {
            track = new BitTrack();
            _bitTracks[address] = track;
        }
        return track;
    }

    private static void AddIfPresent(ISet<string> set, string? address)
    {
        if (!string.IsNullOrWhiteSpace(address))
            set.Add(address.Trim());
    }

    private static List<(double T, float Pos)> BuildCylinderKeyframes(PlcDeviceDocument device,
        List<(double T, string State)> events)
    {
        var keys = new List<(double T, float Pos)>();
        float initial = device.StartsExtended ? 1f : 0f;

        void Add(double t, float pos)
        {
            pos = Math.Clamp(pos, 0f, 1f);
            if (keys.Count == 0 || t > keys[^1].T + 1e-9)
                keys.Add((t, pos));
            else if (Math.Abs(keys[^1].T - t) < 1e-9)
                keys[^1] = (t, pos);
        }

        Add(0.0, initial);
        float position = initial;
        string previousState = "";
        double previousEventT = 0.0;
        foreach ((double t, string state) in events)
        {
            switch (state)
            {
                case "EXTENDING":
                    Add(t, position);
                    break;
                case "EXTENDED":
                    position = 1f;
                    Add(t, 1f);
                    break;
                case "RETRACTING":
                    Add(t, position);
                    break;
                case "RETRACTED":
                    position = 0f;
                    Add(t, 0f);
                    break;
                case "STALLED":
                {
                    double elapsed = Math.Max(0.0, t - previousEventT);
                    if (previousState == "EXTENDING")
                        position = Math.Clamp(position + (float)(elapsed / device.ResolvedStrokeMs), 0f, 1f);
                    else if (previousState == "RETRACTING")
                        position = Math.Clamp(position - (float)(elapsed / device.ResolvedRetractMs), 0f, 1f);
                    Add(t, position);
                    break;
                }
            }
            previousState = state;
            previousEventT = t;
        }
        return keys;
    }

    private static float EvaluatePosition(List<(double T, float Pos)> keys, double t)
    {
        if (keys.Count == 0)
            return 0f;
        if (t <= keys[0].T)
            return keys[0].Pos;
        if (t >= keys[^1].T)
            return keys[^1].Pos;
        int lo = 0, hi = keys.Count - 1;
        while (lo + 1 < hi)
        {
            int mid = (lo + hi) / 2;
            if (keys[mid].T <= t) lo = mid;
            else hi = mid;
        }
        (double t0, float p0) = keys[lo];
        (double t1, float p1) = keys[hi];
        double span = t1 - t0;
        if (span <= 1e-9)
            return p1;
        float fraction = (float)Math.Clamp((t - t0) / span, 0.0, 1.0);
        return p0 + (p1 - p0) * fraction;
    }
}
