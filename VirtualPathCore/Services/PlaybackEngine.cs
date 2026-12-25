using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;

namespace VirtualPathCore.Services;

/// <summary>Formats simulation seconds as <c>mm:ss</c> (total minutes, zero-padded seconds).</summary>
public static class PlaybackTime
{
    public static string Format(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) seconds = 0;
        long total = (long)Math.Floor(seconds);
        long minutes = total / 60;
        long secs = total % 60;
        return $"{minutes:00}:{secs:00}";
    }

    public static string FormatClock(double currentTime, double duration)
        => Format(currentTime) + " / " + Format(duration);
}

/// <summary>One station of the playback layout: identifier, display name and scene-space marker anchor (metres).</summary>
public sealed record PlaybackStation(string Id, string Name, Vector3D<float> Position, int Order);

/// <summary>
/// Scene-side inputs of the playback engine: the station list with scene-metre anchor positions
/// (top-centre of each station's placeholder body) and optional product routes from the scenario.
/// </summary>
public sealed class PlaybackLayout
{
    /// <summary>Vertical offset (metres) of the job marker anchor above the station body top.</summary>
    public const float MarkerLift = 0.05f;

    private readonly PlaybackStation[] _stations;
    private readonly Dictionary<string, PlaybackStation> _stationsById;

    public static PlaybackLayout Empty { get; } = new(Array.Empty<PlaybackStation>(), null);

    public PlaybackLayout(IEnumerable<PlaybackStation>? stations, IEnumerable<KeyValuePair<string, IReadOnlyList<string>>>? productRoutes = null)
    {
        var list = new List<PlaybackStation>();
        _stationsById = new Dictionary<string, PlaybackStation>(StringComparer.Ordinal);
        if (stations != null)
        {
            foreach (var station in stations)
            {
                if (station == null || string.IsNullOrEmpty(station.Id) || _stationsById.ContainsKey(station.Id)) continue;
                list.Add(station);
                _stationsById[station.Id] = station;
            }
        }
        _stations = list.ToArray();

        var routes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (productRoutes != null)
        {
            foreach (var pair in productRoutes)
            {
                if (string.IsNullOrEmpty(pair.Key) || pair.Value == null) continue;
                routes[pair.Key] = pair.Value.Where(id => !string.IsNullOrEmpty(id)).ToArray();
            }
        }
        ProductRoutes = routes;
    }

    public IReadOnlyList<PlaybackStation> Stations => _stations;

    /// <summary>Product id → ordered station ids (Scenario v1 <c>products[].route</c>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> ProductRoutes { get; }

    public bool IsEmpty => _stations.Length == 0;

    public PlaybackStation? FindStation(string? stationId)
        => stationId != null && _stationsById.TryGetValue(stationId, out var station) ? station : null;

    /// <summary>
    /// Build the playback layout from a plant layout (via <see cref="PlantSceneBuilder.BuildSpecs"/> so the
    /// anchor positions match the generated placeholder boxes). Product routes are taken from
    /// <paramref name="scenarioRoutes"/> when supplied.
    /// </summary>
    public static PlaybackLayout FromPlant(PlantLayout? plant, EquipmentLibrary? library = null, ScenarioV1? scenarioRoutes = null)
    {
        var stations = new List<PlaybackStation>();
        if (plant != null)
        {
            var specs = PlantSceneBuilder.BuildSpecs(plant, library);
            int order = 0;
            foreach (var spec in specs)
            {
                if (spec.Kind != PlantSceneSpecKind.StationBody) continue;
                float topY = spec.Position.Y + spec.Size.Y * 0.5f + MarkerLift;
                var name = plant.FindStation(spec.StationId)?.Name ?? spec.StationId;
                stations.Add(new PlaybackStation(spec.StationId, name,
                    new Vector3D<float>(spec.Position.X, topY, spec.Position.Z), order++));
            }
        }

        var routes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (scenarioRoutes?.Products != null)
        {
            foreach (var product in scenarioRoutes.Products)
            {
                if (product == null || string.IsNullOrEmpty(product.Id) || product.Route == null) continue;
                routes[product.Id] = product.Route.Where(id => !string.IsNullOrEmpty(id)).ToArray();
            }
        }
        return new PlaybackLayout(stations, routes);
    }

    /// <summary>Map a Scenario v1 document to a playback layout (stations + product routes).</summary>
    public static PlaybackLayout FromScenario(ScenarioV1? scenario, EquipmentLibrary? library = null)
    {
        if (scenario == null) return Empty;
        var import = ScenarioV1Mapper.ToPlantLayout(scenario, library);
        return FromPlant(import.Plant, library, scenario);
    }
}

/// <summary>Where an active job is in its route at the current playback time.</summary>
public enum JobMovePhase
{
    /// <summary>Arrived at a station and waiting to start.</summary>
    Queued,

    /// <summary>Started at the station and not yet finished there.</summary>
    Processing,

    /// <summary>Finished at <see cref="ActiveJobFrame.FromStationId"/> and heading to <see cref="ActiveJobFrame.ToStationId"/>.</summary>
    Moving
}

/// <summary>Per-station status of a <see cref="PlaybackFrame"/>.</summary>
public readonly record struct StationPlaybackStatus(
    string StationId,
    PlaybackMachineState State,
    int BufferIn,
    int BufferOut,
    int BufferOther,
    string? OrderId,
    string? ProductId)
{
    public int BufferTotal => BufferIn + BufferOut + BufferOther;
}

/// <summary>One active job marker of a <see cref="PlaybackFrame"/>.</summary>
public readonly record struct ActiveJobFrame(
    string JobId,
    string? OrderId,
    string? ProductId,
    JobMovePhase Phase,
    string? FromStationId,
    string? ToStationId,
    Vector3D<float> Position,
    double Progress)
{
    /// <summary>Current (or target, while moving) station of the job.</summary>
    public string? StationId => Phase == JobMovePhase.Moving ? (ToStationId ?? FromStationId) : FromStationId;
}

/// <summary>
/// Frame produced by <see cref="PlaybackEngine"/> at a simulation time. The engine updates the frame in place
/// on every <see cref="PlaybackEngine.Seek"/> / <see cref="PlaybackEngine.Step"/>: copy values (not the frame
/// reference) if you need an immutable snapshot across seeks. Station and job lists are reused, so steady
/// playback does not allocate per frame.
/// </summary>
public sealed class PlaybackFrame
{
    private readonly StationPlaybackStatus[] _stations;
    private readonly List<ActiveJobFrame> _activeJobs = new();
    private readonly Dictionary<string, int> _stationIndex;

    internal PlaybackFrame(Dictionary<string, int> stationIndex, StationPlaybackStatus[] stations)
    {
        _stationIndex = stationIndex;
        _stations = stations;
    }

    public double Time { get; internal set; }
    public double Duration { get; internal set; }
    public int CompletedUnits { get; internal set; }
    public int CompletedOrders { get; internal set; }

    /// <summary>Status of every known station (layout stations first, then stations discovered in events).</summary>
    public IReadOnlyList<StationPlaybackStatus> Stations => _stations;

    /// <summary>Jobs active at <see cref="Time"/>, ordered by first appearance in the log.</summary>
    public IReadOnlyList<ActiveJobFrame> ActiveJobs => _activeJobs;

    public bool TryGetStation(string? stationId, out StationPlaybackStatus status)
    {
        if (stationId != null && _stationIndex.TryGetValue(stationId, out int index))
        {
            status = _stations[index];
            return true;
        }
        status = default;
        return false;
    }

    public PlaybackMachineState StateOf(string? stationId)
        => TryGetStation(stationId, out var status) ? status.State : PlaybackMachineState.Idle;

    internal void BeginEvaluate(double time, double duration)
    {
        Time = time;
        Duration = duration;
        _activeJobs.Clear();
    }

    internal void SetStation(int index, in StationPlaybackStatus status) => _stations[index] = status;

    internal void AddJob(in ActiveJobFrame job) => _activeJobs.Add(job);
}

/// <summary>
/// Deterministic playback engine over a <see cref="PlaybackEventLog"/>: indexes per-station machine-state
/// timelines, buffer occupancy timelines, job visits and order completions once, then evaluates a
/// <see cref="PlaybackFrame"/> for any time via binary search / interval-tree query (O(log n + active jobs)).
/// <para>
/// Supported controls: <see cref="Play"/>, <see cref="Pause"/>, <see cref="Seek"/> (clamped to
/// [0, <see cref="Duration"/>]), <see cref="Step"/> (advances only while playing by <c>deltaSeconds × speed</c>,
/// speed clamped to 1–60×, pauses and clamps at the end) and <see cref="Speed"/>.
/// </para>
/// <para>
/// Job motion: jobs sit at their station while queued (<c>job.arrive</c>) or processing (<c>job.start</c>);
/// between <c>job.finish</c> at station A and the next <c>job.start</c> at station B the marker is linearly
/// interpolated between the two station anchors by time. Logs without finish events snap to the station of the
/// latest <c>job.arrive</c>/<c>job.start</c> (fallback). A job ends at its terminal finish (last finish with no
/// later start); it counts as a completed unit when that finish is not scrapped and at the last station of the
/// product route (or any unscrapped terminal finish when no route is known). Logs without job events fall back
/// to the cumulative <c>data.produced</c> of <c>order.done</c> events.
/// </para>
/// </summary>
public sealed class PlaybackEngine
{
    public const double MinSpeed = 1.0;
    public const double MaxSpeed = 60.0;
    public const double DefaultSpeed = 1.0;

    private readonly PlaybackEventLog _log;
    private readonly PlaybackLayout _layout;
    private readonly List<Station> _stations = new();
    private readonly Dictionary<string, int> _stationIndex = new(StringComparer.Ordinal);

    private readonly List<List<(double T, string State, string? OrderId, string? ProductId)>> _machineRaw = new();
    private readonly List<double>[] _machineTimes;
    private readonly List<MachineEntry>[] _machineEntries;

    private readonly List<BufferTrack> _buffers = new();
    private readonly int[] _bufferIn;
    private readonly int[] _bufferOut;
    private readonly int[] _bufferOther;

    private readonly List<JobTimeline> _jobs = new();
    private readonly IntervalTree _jobIntervals;
    private readonly double[] _completedUnitTimes; // from terminal finishes when job events exist
    private readonly double[] _fallbackProducedTimes; // order.done cumulative produced
    private readonly int[] _fallbackProducedCumulative;
    private readonly bool _hasJobEvents;
    private readonly double[] _orderDoneTimes;

    private PlaybackFrame _frame;
    private double _currentTime;
    private double _speed = DefaultSpeed;
    private bool _isPlaying;

    public PlaybackEngine(PlaybackEventLog log, PlaybackLayout? layout = null)
    {
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _layout = layout ?? PlaybackLayout.Empty;

        foreach (var station in _layout.Stations)
            AddStation(station.Id, station.Name, station.Position, hasPosition: true);

        // ---- Pass 1: machine state timelines, buffers, order events, raw job events ----
        var rawJobs = new Dictionary<string, JobBuild>(StringComparer.Ordinal);
        var jobOrder = new List<string>();
        var orderDone = new List<(double T, int Produced)>();

        foreach (var ev in _log.Events)
        {
            switch (ev.Type)
            {
                case SimEventTypes.MachineState:
                {
                    int index = EnsureStation(ev.EntityId);
                    _machineRaw[index].Add((ev.T, ev.State ?? "", ev.OrderId, ev.ProductId));
                    break;
                }
                case SimEventTypes.BufferPush:
                case SimEventTypes.BufferPop:
                {
                    int bIndex = EnsureBuffer(ev);
                    var track = _buffers[bIndex];
                    bool push = ev.Type == SimEventTypes.BufferPush;
                    double? occupancy = ev.Data?.Occupancy;
                    int next;
                    if (occupancy is { } absolute && double.IsFinite(absolute))
                        next = Math.Max(0, (int)Math.Round(absolute));
                    else
                        next = push ? track.LastOccupancy + 1 : Math.Max(0, track.LastOccupancy - 1);
                    track.LastOccupancy = next;
                    track.Times.Add(ev.T);
                    track.Occupancy.Add(next);
                    break;
                }
                case SimEventTypes.OrderDone:
                {
                    double produced = ev.Data?.Produced is { } p && double.IsFinite(p) && p > 0 ? Math.Round(p) : 1;
                    orderDone.Add((ev.T, (int)produced));
                    break;
                }
                case SimEventTypes.JobArrive:
                case SimEventTypes.JobStart:
                case SimEventTypes.JobFinish:
                {
                    if (!rawJobs.TryGetValue(ev.EntityId, out var build))
                    {
                        build = new JobBuild(ev.EntityId, ev.OrderId, ev.ProductId);
                        rawJobs[ev.EntityId] = build;
                        jobOrder.Add(ev.EntityId);
                    }
                    build.OrderId ??= ev.OrderId;
                    build.ProductId ??= ev.ProductId;
                    var kind = ev.Type == SimEventTypes.JobArrive ? JobEventKind.Arrive
                        : ev.Type == SimEventTypes.JobStart ? JobEventKind.Start
                        : JobEventKind.Finish;
                    int? visit = ev.Data?.Visit is { } v && double.IsFinite(v) ? (int)Math.Round(v) : null;
                    build.Events.Add(new RawJobEvent(ev.T, kind, ev.StationId, visit, ev.Data?.Scrapped ?? false));
                    break;
                }
            }
        }

        // ---- Finalize stations & machine timelines ----
        _machineTimes = new List<double>[_stations.Count];
        _machineEntries = new List<MachineEntry>[_stations.Count];
        for (int i = 0; i < _stations.Count; i++)
        {
            _machineTimes[i] = new List<double>();
            _machineEntries[i] = new List<MachineEntry>();
            foreach (var entry in _machineRaw[i])
            {
                _machineTimes[i].Add(entry.T);
                _machineEntries[i].Add(new MachineEntry(SimEvent.ParseState(entry.State), entry.OrderId, entry.ProductId));
            }
        }

        // ---- Per-station buffer counters ----
        _bufferIn = new int[_stations.Count];
        _bufferOut = new int[_stations.Count];
        _bufferOther = new int[_stations.Count];

        // ---- Finalize jobs ----
        _hasJobEvents = jobOrder.Count > 0;
        var completedUnitTimes = new List<double>();
        var intervals = new List<JobInterval>();
        foreach (string jobId in jobOrder)
        {
            var build = rawJobs[jobId];
            var timeline = BuildJobTimeline(build, out JobInterval interval);
            int index = _jobs.Count;
            _jobs.Add(timeline);
            if (interval.End > interval.Start && timeline.HasAnyStation)
                intervals.Add(interval with { JobIndex = index });
            if (timeline.CompletedGood)
                completedUnitTimes.Add(timeline.End);
        }
        completedUnitTimes.Sort();
        _completedUnitTimes = completedUnitTimes.ToArray();
        _jobIntervals = new IntervalTree(intervals);

        // ---- Order completions & produced fallback ----
        orderDone.Sort((a, b) => a.T.CompareTo(b.T));
        var doneTimes = new double[orderDone.Count];
        var producedTimes = new double[orderDone.Count];
        var producedCumulative = new int[orderDone.Count];
        int cumulative = 0;
        for (int i = 0; i < orderDone.Count; i++)
        {
            doneTimes[i] = orderDone[i].T;
            producedTimes[i] = orderDone[i].T;
            cumulative += orderDone[i].Produced;
            producedCumulative[i] = cumulative;
        }
        _orderDoneTimes = doneTimes;
        _fallbackProducedTimes = producedTimes;
        _fallbackProducedCumulative = producedCumulative;

        // ---- Frame ----
        var initialStations = new StationPlaybackStatus[_stations.Count];
        for (int i = 0; i < initialStations.Length; i++)
            initialStations[i] = new StationPlaybackStatus(_stations[i].Id, PlaybackMachineState.Idle, 0, 0, 0, null, null);
        _frame = new PlaybackFrame(_stationIndex, initialStations);
        _currentTime = 0;
        Evaluate();
    }

    public PlaybackEventLog Log => _log;
    public PlaybackLayout Layout => _layout;
    public double Duration => _log.Duration;
    public double CurrentTime => _currentTime;
    public bool IsPlaying => _isPlaying;
    public bool IsEmpty => _log.EventCount == 0;
    public PlaybackFrame CurrentFrame => _frame;

    /// <summary>Playback speed multiplier, clamped to 1–60×.</summary>
    public double Speed
    {
        get => _speed;
        set => _speed = ClampSpeed(value);
    }

    /// <summary>Raised after every evaluation that changes <see cref="CurrentTime"/> (seek, step, play restart, reset).</summary>
    public event Action<PlaybackFrame>? FrameChanged;

    /// <summary>Raised when playback reaches <see cref="Duration"/> during <see cref="Step"/>.</summary>
    public event Action? PlaybackEnded;

    public static double ClampSpeed(double speed)
        => double.IsFinite(speed) ? Math.Clamp(speed, MinSpeed, MaxSpeed) : DefaultSpeed;

    /// <summary>Start or resume playback. Restarts from 0 when the playhead is at the end. Returns false for an empty timeline.</summary>
    public bool Play()
    {
        if (Duration <= 0)
        {
            _isPlaying = false;
            return false;
        }
        if (_currentTime >= Duration)
        {
            _currentTime = 0;
            Evaluate();
            FrameChanged?.Invoke(_frame);
        }
        _isPlaying = true;
        return true;
    }

    public void Pause() => _isPlaying = false;

    public void TogglePlayPause()
    {
        if (_isPlaying) Pause();
        else Play();
    }

    /// <summary>Stop playback and rewind to 0.</summary>
    public void Reset()
    {
        _isPlaying = false;
        _currentTime = 0;
        Evaluate();
        FrameChanged?.Invoke(_frame);
    }

    /// <summary>Evaluate the frame at <paramref name="time"/> (clamped to [0, Duration]) and raise <see cref="FrameChanged"/>.</summary>
    public PlaybackFrame Seek(double time)
    {
        _currentTime = ClampTime(time);
        Evaluate();
        FrameChanged?.Invoke(_frame);
        return _frame;
    }

    /// <summary>
    /// Advance playback by <paramref name="deltaSeconds"/> of real time while playing. The simulation advances by
    /// <c>deltaSeconds × speed</c> (speed clamped to 1–60×; <see cref="Speed"/> is used when <paramref name="speed"/>
    /// is null). At the end of the timeline the time is clamped to <see cref="Duration"/>, playback pauses and
    /// <see cref="PlaybackEnded"/> is raised. Returns true when the time was advanced.
    /// </summary>
    public bool Step(double deltaSeconds, double? speed = null)
    {
        if (!_isPlaying || !(deltaSeconds > 0) || !double.IsFinite(deltaSeconds))
            return false;

        double effectiveSpeed = ClampSpeed(speed ?? _speed);
        double next = _currentTime + deltaSeconds * effectiveSpeed;
        bool ended = next >= Duration;
        if (ended)
        {
            next = Duration;
            _isPlaying = false;
        }
        else if (next < 0)
        {
            next = 0;
        }
        _currentTime = next;
        Evaluate();
        FrameChanged?.Invoke(_frame);
        if (ended)
            PlaybackEnded?.Invoke();
        return true;
    }

    private double ClampTime(double time)
    {
        if (!double.IsFinite(time) || time < 0) return 0;
        double duration = Duration;
        return time > duration ? duration : time;
    }

    // ------------------------------------------------------------------ indexing helpers

    private int AddStation(string id, string name, Vector3D<float> position, bool hasPosition)
    {
        int index = _stations.Count;
        _stations.Add(new Station(id, name, position, hasPosition));
        _stationIndex[id] = index;
        _machineRaw.Add(new List<(double T, string State, string? OrderId, string? ProductId)>());
        return index;
    }

    private int EnsureStation(string id)
    {
        if (_stationIndex.TryGetValue(id, out int existing)) return existing;
        return AddStation(id, id, Vector3D<float>.Zero, hasPosition: false);
    }

    private int EnsureBuffer(SimEvent ev)
    {
        int existing = _buffers.FindIndex(b => string.Equals(b.BufferId, ev.EntityId, StringComparison.Ordinal));
        if (existing >= 0) return existing;

        string? stationId = ev.StationId;
        if (string.IsNullOrEmpty(stationId))
        {
            int dot = ev.EntityId.LastIndexOf('.');
            stationId = dot > 0 ? ev.EntityId.Substring(0, dot) : ev.EntityId;
        }
        int stationIndex = EnsureStation(stationId!);
        BufferKind kind = ev.EntityId.EndsWith(".in", StringComparison.Ordinal) ? BufferKind.In
            : ev.EntityId.EndsWith(".out", StringComparison.Ordinal) ? BufferKind.Out
            : BufferKind.Other;
        _buffers.Add(new BufferTrack(ev.EntityId, stationIndex, kind));
        return _buffers.Count - 1;
    }

    private JobTimeline BuildJobTimeline(JobBuild build, out JobInterval interval)
    {
        // Stable sort by T: raw events were appended in log order, so ties keep their file order.
        var events = build.Events;
        var indexed = new List<(RawJobEvent Event, int Index)>(events.Count);
        for (int i = 0; i < events.Count; i++) indexed.Add((events[i], i));
        indexed.Sort((a, b) =>
        {
            int byTime = a.Event.T.CompareTo(b.Event.T);
            return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
        });
        events.Clear();
        foreach (var item in indexed) events.Add(item.Event);

        _layout.ProductRoutes.TryGetValue(build.ProductId ?? "", out var route);

        var resolved = new JobEvent[events.Count];
        string? currentStation = null;
        int visitCounter = 0;
        for (int i = 0; i < events.Count; i++)
        {
            var raw = events[i];
            string? station = raw.StationId;
            switch (raw.Kind)
            {
                case JobEventKind.Arrive:
                    station ??= route is { Count: > 0 } ? route[0] : currentStation;
                    if (station != null) currentStation = station;
                    break;
                case JobEventKind.Start:
                    int visit = raw.Visit ?? visitCounter + 1;
                    if (visit > visitCounter) visitCounter = visit;
                    station ??= route != null && visit >= 1 && visit <= route.Count ? route[visit - 1] : currentStation;
                    if (station == null && route is { Count: > 0 }) station = route[0];
                    if (station != null) currentStation = station;
                    break;
                case JobEventKind.Finish:
                    station ??= currentStation;
                    break;
            }
            resolved[i] = new JobEvent(raw.T, raw.Kind, station, raw.Scrapped);
        }

        double start = resolved.Length > 0 ? resolved[0].T : 0;
        double end = double.PositiveInfinity;
        bool completedGood = false;

        int lastFinish = -1;
        for (int i = resolved.Length - 1; i >= 0; i--)
        {
            if (resolved[i].Kind == JobEventKind.Finish) { lastFinish = i; break; }
        }
        if (lastFinish >= 0)
        {
            bool startAfter = false;
            for (int i = lastFinish + 1; i < resolved.Length; i++)
                if (resolved[i].Kind == JobEventKind.Start) { startAfter = true; break; }
            if (!startAfter)
            {
                end = resolved[lastFinish].T;
                if (!resolved[lastFinish].Scrapped)
                {
                    if (route is { Count: > 0 })
                        completedGood = string.Equals(resolved[lastFinish].StationId, route[^1], StringComparison.Ordinal);
                    else
                        completedGood = true;
                }
            }
        }

        bool hasAnyStation = false;
        foreach (var ev in resolved)
        {
            if (ev.StationId != null) { hasAnyStation = true; break; }
        }

        interval = new JobInterval(start, end, 0);
        return new JobTimeline(build.Id, build.OrderId, build.ProductId, resolved, start, end, completedGood, hasAnyStation);
    }

    // ------------------------------------------------------------------ evaluation

    private void Evaluate()
    {
        double t = _currentTime;
        _frame.BeginEvaluate(t, Duration);

        // Reset per-station buffer counters.
        Array.Clear(_bufferIn, 0, _bufferIn.Length);
        Array.Clear(_bufferOut, 0, _bufferOut.Length);
        Array.Clear(_bufferOther, 0, _bufferOther.Length);
        for (int b = 0; b < _buffers.Count; b++)
        {
            var track = _buffers[b];
            int occupancy = track.OccupancyAt(t);
            switch (track.Kind)
            {
                case BufferKind.In: _bufferIn[track.StationIndex] += occupancy; break;
                case BufferKind.Out: _bufferOut[track.StationIndex] += occupancy; break;
                default: _bufferOther[track.StationIndex] += occupancy; break;
            }
        }

        for (int i = 0; i < _stations.Count; i++)
        {
            PlaybackMachineState state = PlaybackMachineState.Idle;
            string? orderId = null, productId = null;
            var times = _machineTimes[i];
            int m = LastIndexAtOrBefore(times, t);
            if (m >= 0)
            {
                var entry = _machineEntries[i][m];
                state = entry.State;
                orderId = entry.OrderId;
                productId = entry.ProductId;
            }
            _frame.SetStation(i, new StationPlaybackStatus(_stations[i].Id, state,
                _bufferIn[i], _bufferOut[i], _bufferOther[i], orderId, productId));
        }

        if (_hasJobEvents)
        {
            _activeBuffer.Clear();
            _jobIntervals.Query(t, _activeBuffer);
            _activeBuffer.Sort();
            foreach (int jobIndex in _activeBuffer)
            {
                if (TryEvaluateJob(_jobs[jobIndex], t, out var job))
                    _frame.AddJob(job);
            }
            _frame.CompletedUnits = CountAtOrBefore(_completedUnitTimes, t, inclusive: true);
        }
        else
        {
            _frame.CompletedUnits = FallbackProducedAt(t);
        }
        _frame.CompletedOrders = CountAtOrBefore(_orderDoneTimes, t, inclusive: true);
    }

    private readonly List<int> _activeBuffer = new();

    private bool TryEvaluateJob(JobTimeline job, double t, out ActiveJobFrame frame)
    {
        frame = default;
        var events = job.Events;
        if (events.Length == 0 || t < job.Start || t >= job.End)
            return false;

        int idx = LastIndexAtOrBeforeJob(events, t);
        if (idx < 0) return false;
        var ev = events[idx];

        switch (ev.Kind)
        {
            case JobEventKind.Arrive:
            case JobEventKind.Start:
            {
                if (!TryGetStationPosition(ev.StationId, out var pos)) return false;
                frame = new ActiveJobFrame(job.Id, job.OrderId, job.ProductId,
                    ev.Kind == JobEventKind.Arrive ? JobMovePhase.Queued : JobMovePhase.Processing,
                    ev.StationId, ev.StationId, pos, 0);
                return true;
            }
            case JobEventKind.Finish:
            {
                // idx is the last event at or before t, so the next event (if any) is the following visit's start.
                int next = idx + 1;
                if (next < events.Length && events[next].Kind == JobEventKind.Start)
                {
                    var nextStart = events[next];
                    bool hasFrom = TryGetStationPosition(ev.StationId, out var pFrom);
                    bool hasTo = TryGetStationPosition(nextStart.StationId, out var pTo);
                    if (!hasFrom && !hasTo) return false;
                    double span = nextStart.T - ev.T;
                    double u = span > 1e-9 ? Math.Clamp((t - ev.T) / span, 0.0, 1.0) : 1.0;
                    Vector3D<float> pos;
                    if (hasFrom && hasTo)
                        pos = pFrom + (pTo - pFrom) * (float)u;
                    else
                        pos = hasFrom ? pFrom : pTo;
                    frame = new ActiveJobFrame(job.Id, job.OrderId, job.ProductId, JobMovePhase.Moving,
                        ev.StationId, nextStart.StationId, pos, u);
                    return true;
                }
                // No following start: keep the marker at the finish station (still active until End).
                if (!TryGetStationPosition(ev.StationId, out var parked)) return false;
                frame = new ActiveJobFrame(job.Id, job.OrderId, job.ProductId, JobMovePhase.Moving,
                    ev.StationId, ev.StationId, parked, 1.0);
                return true;
            }
            default:
                return false;
        }
    }

    private bool TryGetStationPosition(string? stationId, out Vector3D<float> position)
    {
        if (stationId != null && _stationIndex.TryGetValue(stationId, out int index) && _stations[index].HasPosition)
        {
            position = _stations[index].Position;
            return true;
        }
        position = Vector3D<float>.Zero;
        return false;
    }

    private int FallbackProducedAt(double t)
    {
        int idx = LastIndexAtOrBefore(_fallbackProducedTimes, t);
        return idx >= 0 ? _fallbackProducedCumulative[idx] : 0;
    }

    /// <summary>Index of the last entry with time &lt;= <paramref name="t"/> in a non-decreasing array, or -1.</summary>
    private static int LastIndexAtOrBefore(double[] times, double t)
    {
        int lo = 0, hi = times.Length - 1, result = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (times[mid] <= t) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }

    private static int LastIndexAtOrBefore(List<double> times, double t)
    {
        int lo = 0, hi = times.Count - 1, result = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (times[mid] <= t) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }

    private static int LastIndexAtOrBeforeJob(JobEvent[] events, double t)
    {
        int lo = 0, hi = events.Length - 1, result = -1;
        while (lo <= hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            if (events[mid].T <= t) { result = mid; lo = mid + 1; }
            else hi = mid - 1;
        }
        return result;
    }

    private static int CountAtOrBefore(double[] sortedTimes, double t, bool inclusive)
    {
        int lo = 0, hi = sortedTimes.Length, result = 0;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            bool ok = inclusive ? sortedTimes[mid] <= t : sortedTimes[mid] < t;
            if (ok) { result = mid + 1; lo = mid + 1; }
            else hi = mid;
        }
        return result;
    }

    // ------------------------------------------------------------------ nested data

    private enum BufferKind { In, Out, Other }
    private enum JobEventKind { Arrive, Start, Finish }

    private sealed class Station
    {
        public Station(string id, string name, Vector3D<float> position, bool hasPosition)
        {
            Id = id; Name = name; Position = position; HasPosition = hasPosition;
        }
        public string Id { get; }
        public string Name { get; }
        public Vector3D<float> Position { get; }
        public bool HasPosition { get; }
    }

    private readonly record struct MachineEntry(PlaybackMachineState State, string? OrderId, string? ProductId);

    private readonly record struct RawJobEvent(double T, JobEventKind Kind, string? StationId, int? Visit, bool Scrapped);

    private readonly record struct JobEvent(double T, JobEventKind Kind, string? StationId, bool Scrapped);

    private sealed class JobBuild
    {
        public JobBuild(string id, string? orderId, string? productId)
        {
            Id = id; OrderId = orderId; ProductId = productId;
        }
        public string Id { get; }
        public string? OrderId { get; set; }
        public string? ProductId { get; set; }
        public List<RawJobEvent> Events { get; } = new();
    }

    private sealed class JobTimeline
    {
        public JobTimeline(string id, string? orderId, string? productId, JobEvent[] events, double start, double end, bool completedGood, bool hasAnyStation)
        {
            Id = id; OrderId = orderId; ProductId = productId; Events = events; Start = start; End = end;
            CompletedGood = completedGood; HasAnyStation = hasAnyStation;
        }
        public string Id { get; }
        public string? OrderId { get; }
        public string? ProductId { get; }
        public JobEvent[] Events { get; }
        public double Start { get; }
        public double End { get; }
        public bool CompletedGood { get; }
        public bool HasAnyStation { get; }
    }

    private sealed class BufferTrack
    {
        public BufferTrack(string bufferId, int stationIndex, BufferKind kind)
        {
            BufferId = bufferId; StationIndex = stationIndex; Kind = kind;
        }
        public string BufferId { get; }
        public int StationIndex { get; }
        public BufferKind Kind { get; }
        public List<double> Times { get; } = new();
        public List<int> Occupancy { get; } = new();
        public int LastOccupancy { get; set; }

        public int OccupancyAt(double t)
        {
            int idx = LastIndexAtOrBefore(Times, t);
            return idx >= 0 ? Occupancy[idx] : 0;
        }
    }

    private readonly record struct JobInterval(double Start, double End, int JobIndex);

    /// <summary>
    /// Static centered interval tree for half-open intervals [Start, End). A stabbing query returns every job
    /// whose active interval contains <paramref name="t"/> in O(log n + k).
    /// </summary>
    private sealed class IntervalTree
    {
        private sealed class Node
        {
            public double Center;
            public JobInterval[] ByStart = Array.Empty<JobInterval>();
            public double[] StartKeys = Array.Empty<double>();
            public JobInterval[] ByEnd = Array.Empty<JobInterval>();
            public double[] EndKeys = Array.Empty<double>();
            public Node? Left;
            public Node? Right;
        }

        private readonly Node? _root;

        public IntervalTree(List<JobInterval> intervals)
        {
            _root = Build(intervals);
        }

        public void Query(double t, List<int> results)
        {
            var node = _root;
            while (node != null)
            {
                if (t < node.Center)
                {
                    // All intervals crossing Center have End > Center > t, so only Start <= t matters.
                    for (int i = 0; i < node.StartKeys.Length && node.StartKeys[i] <= t; i++)
                        results.Add(node.ByStart[i].JobIndex);
                    node = node.Left;
                }
                else if (t > node.Center)
                {
                    // All intervals crossing Center have Start <= Center < t, so only End > t matters.
                    for (int i = 0; i < node.EndKeys.Length && node.EndKeys[i] > t; i++)
                        results.Add(node.ByEnd[i].JobIndex);
                    node = node.Right;
                }
                else
                {
                    for (int i = 0; i < node.ByStart.Length; i++)
                        results.Add(node.ByStart[i].JobIndex);
                    return;
                }
            }
        }

        private static Node? Build(List<JobInterval> intervals)
        {
            if (intervals.Count == 0) return null;
            var midpoints = new double[intervals.Count];
            for (int i = 0; i < intervals.Count; i++)
            {
                var interval = intervals[i];
                midpoints[i] = double.IsPositiveInfinity(interval.End)
                    ? interval.Start + 1e9
                    : interval.Start + (interval.End - interval.Start) * 0.5;
            }
            Array.Sort(midpoints);
            double center = midpoints[midpoints.Length / 2];

            var left = new List<JobInterval>();
            var right = new List<JobInterval>();
            var crossing = new List<JobInterval>();
            foreach (var interval in intervals)
            {
                if (interval.End <= center) left.Add(interval);
                else if (interval.Start > center) right.Add(interval);
                else crossing.Add(interval);
            }

            var node = new Node { Center = center };
            crossing.Sort((a, b) =>
            {
                int c = a.Start.CompareTo(b.Start);
                return c != 0 ? c : a.JobIndex.CompareTo(b.JobIndex);
            });
            node.ByStart = crossing.ToArray();
            node.StartKeys = new double[node.ByStart.Length];
            for (int i = 0; i < node.ByStart.Length; i++) node.StartKeys[i] = node.ByStart[i].Start;

            var byEnd = new List<JobInterval>(crossing);
            byEnd.Sort((a, b) =>
            {
                int c = b.End.CompareTo(a.End);
                return c != 0 ? c : a.JobIndex.CompareTo(b.JobIndex);
            });
            node.ByEnd = byEnd.ToArray();
            node.EndKeys = new double[node.ByEnd.Length];
            for (int i = 0; i < node.ByEnd.Length; i++) node.EndKeys[i] = node.ByEnd[i].End;

            node.Left = Build(left);
            node.Right = Build(right);
            return node;
        }
    }
}
