using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Services;

namespace VirtualPathCore.ViewModels;

/// <summary>One entry of the playback speed selector (1× 2× 5× 10× 30× 60×).</summary>
public sealed class PlaybackSpeedOption
{
    public PlaybackSpeedOption(int speed)
    {
        Speed = speed;
        Label = speed.ToString(CultureInfo.InvariantCulture) + "×";
    }

    public int Speed { get; }
    public string Label { get; }
    public override string ToString() => Label;
}

/// <summary>Legend entry of a machine state (swatch colour + localized label).</summary>
public sealed class PlaybackLegendItem
{
    public PlaybackLegendItem(PlaybackMachineState state, string label, IBrush swatch, string colorHex)
    {
        State = state;
        Label = label;
        Swatch = swatch;
        ColorHex = colorHex;
    }

    public PlaybackMachineState State { get; }
    public string Label { get; }
    public IBrush Swatch { get; }
    public string ColorHex { get; }
}

/// <summary>Formatted per-station KPI panel shown while a station is selected during playback.</summary>
public sealed class StationKpiPanel
{
    public string StationId { get; init; } = "";
    public string Title { get; init; } = "";
    public bool HasData { get; init; }
    public bool HasNoData => !HasData;
    public bool IsBottleneck { get; init; }
    public string BottleneckBadge { get; init; } = "";
    public string UtilizationText { get; init; } = "–";
    public string OeeText { get; init; } = "–";
    public string BlockedText { get; init; } = "–";
    public string StarvedText { get; init; } = "–";
    public string CompletedText { get; init; } = "–";

    internal static StationKpiPanel NoData(string stationId, string title, bool isBottleneck, string bottleneckBadge) => new()
    {
        StationId = stationId,
        Title = title,
        HasData = false,
        IsBottleneck = isBottleneck,
        BottleneckBadge = bottleneckBadge
    };
}

/// <summary>
/// UI-free view model of the simulation playback dock: data source (sim server or local files), load with
/// progress / error states, play / pause / speed / seek via <see cref="PlaybackEngine"/>, run KPI summary,
/// bottleneck toggle, legend and the selected-station KPI panel. A <see cref="IPlaybackClock"/> (Avalonia
/// <c>DispatcherTimer</c> by default, manual clock in tests) drives real-time playback; station weighting is
/// provided by <c>layoutProvider</c> (current plant / scenario) at load time and on <see cref="RefreshLayout"/>.
/// </summary>
public partial class PlaybackViewModel : ViewModelBase, IDisposable
{
    private readonly ISimRunClient _client;
    private readonly IPlaybackClock _clock;
    private readonly Func<PlaybackLayout> _layoutProvider;

    private PlaybackEventLog? _log;
    private PlaybackEngine? _engine;
    private PlaybackLayout _layout = PlaybackLayout.Empty;
    private int? _loadedSeed;
    private string _loadedSource = "";
    private string _primaryBottleneckId = "";
    // Load generation: the token source of the load currently allowed to mutate state (null when idle/disposed).
    // A superseding load, Reset() or Dispose() detaches it so the old continuation cannot overwrite state.
    private CancellationTokenSource? _loadCts;
    private bool _disposed;

    public PlaybackViewModel(ISimRunClient? client = null, IPlaybackClock? clock = null, Func<PlaybackLayout>? layoutProvider = null)
    {
        _client = client ?? new SimRunClient();
        _clock = clock ?? new AvaloniaPlaybackClock();
        _layoutProvider = layoutProvider ?? (() => PlaybackLayout.Empty);
        _selectedSpeedOption = SpeedOptions[0];
        RebuildLegend();
    }

    // ---------- events ----------

    /// <summary>Raised whenever the current playback frame changed (load, seek, step, layout refresh).</summary>
    public event Action<PlaybackFrame>? FrameChanged;

    /// <summary>Raised when presentation inputs changed without the time moving (run loaded / reset, bottleneck toggle, layout refresh).</summary>
    public event Action? StateChanged;

    // ---------- data source ----------

    [ObservableProperty] private string _serverUrl = "http://localhost:8090";
    [ObservableProperty] private string _runId = "";
    [ObservableProperty] private string _seedText = "";
    [ObservableProperty] private string _runJsonPath = "";
    [ObservableProperty] private string _eventsPath = "";
    [ObservableProperty] private string _statusText = "";
    [ObservableProperty] private string _errorText = "";
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private string _runSummaryText = "";

    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStatus));
    partial void OnErrorTextChanged(string value) => OnPropertyChanged(nameof(HasError));
    partial void OnIsLoadingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanLoad));
    }

    public bool HasStatus => !string.IsNullOrWhiteSpace(StatusText);
    public bool HasError => !string.IsNullOrWhiteSpace(ErrorText);
    public bool CanLoad => !IsLoading;
    public bool HasRun => Run != null;

    /// <summary>Loaded run record (null for events-only playback).</summary>
    public SimRunRecord? Run { get; private set; }

    /// <summary>Event log of the last successful load, or null.</summary>
    public PlaybackEventLog? Log => _log;

    /// <summary>Engine of the last successful load, or null (exposed for tests and advanced callers).</summary>
    public PlaybackEngine? Engine => _engine;

    public PlaybackFrame? CurrentFrame => _engine?.CurrentFrame;

    public PlaybackLayout Layout => _layout;

    // ---------- playback state ----------

    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private double _currentTime;
    [ObservableProperty] private double _duration;
    [ObservableProperty] private string _timeText = "00:00 / 00:00";
    [ObservableProperty] private int _completedUnits;
    [ObservableProperty] private int _completedOrders;
    [ObservableProperty] private int _activeJobCount;
    [ObservableProperty] private int _selectedSpeed = 1;
    [ObservableProperty] private PlaybackSpeedOption? _selectedSpeedOption;
    [ObservableProperty] private bool _showBottlenecks = true;

    public IReadOnlyList<PlaybackSpeedOption> SpeedOptions { get; } = new[] { 1, 2, 5, 10, 30, 60 }.Select(s => new PlaybackSpeedOption(s)).ToArray();

    public bool HasEvents => _engine != null;
    public double MaxScrubTime => Duration;
    public bool CanPlay => _engine != null && !IsPlaying && Duration > 0;
    public bool CanPause => _engine != null && IsPlaying;

    partial void OnIsPlayingChanged(bool value)
    {
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanPause));
    }

    partial void OnDurationChanged(double value)
    {
        OnPropertyChanged(nameof(MaxScrubTime));
        OnPropertyChanged(nameof(CanPlay));
    }

    partial void OnSelectedSpeedChanged(int value)
    {
        int clamped = Math.Clamp(value, 1, 60);
        if (clamped != value)
        {
            SelectedSpeed = clamped;
            return;
        }
        if (_engine != null) _engine.Speed = clamped;
        var option = SpeedOptions.FirstOrDefault(o => o.Speed == clamped);
        if (!ReferenceEquals(SelectedSpeedOption, option))
        {
            _syncingSpeed = true;
            try { SelectedSpeedOption = option; }
            finally { _syncingSpeed = false; }
        }
    }

    private bool _syncingSpeed;
    private bool _syncingTime;

    partial void OnCurrentTimeChanged(double value)
    {
        // The timeline scrubber writes CurrentTime directly; mirror user seeks into the engine. Values pushed
        // from the engine are flagged so they do not seek again.
        if (_syncingTime || _engine == null || !double.IsFinite(value)) return;
        if (Math.Abs(_engine.CurrentTime - value) > 1e-6)
            _engine.Seek(value);
    }

    partial void OnSelectedSpeedOptionChanged(PlaybackSpeedOption? value)
    {
        if (_syncingSpeed || value == null) return;
        if (SelectedSpeed != value.Speed)
            SelectedSpeed = value.Speed;
    }

    partial void OnShowBottlenecksChanged(bool value) => StateChanged?.Invoke();

    /// <summary>Station id of the rank-1 bottleneck (highlighted when <see cref="ShowBottlenecks"/> is on), or empty.</summary>
    public string PrimaryBottleneckId => _primaryBottleneckId;

    /// <summary>Bottleneck stations to highlight in the scene (the rank-1 bottleneck, or empty when the run has none).</summary>
    public IReadOnlyCollection<string> BottleneckStationIds
        => string.IsNullOrEmpty(_primaryBottleneckId) ? Array.Empty<string>() : new[] { _primaryBottleneckId };

    // ---------- legend & selected station ----------

    public ObservableCollection<PlaybackLegendItem> LegendItems { get; } = new();

    [ObservableProperty] private string? _selectedStationId;
    [ObservableProperty] private StationKpiPanel? _selectedStationStats;

    public bool HasSelectedStation => SelectedStationStats != null;

    partial void OnSelectedStationStatsChanged(StationKpiPanel? value)
    {
        OnPropertyChanged(nameof(HasSelectedStation));
    }

    /// <summary>Select a station for the KPI panel (null / empty clears it).</summary>
    public void SelectStation(string? stationId)
    {
        string? normalized = string.IsNullOrWhiteSpace(stationId) ? null : stationId!.Trim();
        if (!string.Equals(SelectedStationId, normalized, StringComparison.Ordinal))
            SelectedStationId = normalized;
        RecomputeSelectedStationStats();
    }

    // ---------- loading ----------

    /// <summary>
    /// Progress sink that stays on the calling (UI) thread when a <see cref="SynchronizationContext"/> exists and
    /// otherwise runs inline (unit tests). <see cref="PlaybackEventLog.LoadAsync"/> reports from its reader loop
    /// after an internal <c>ConfigureAwait(false)</c>, so without this hop a network/file load would write
    /// <see cref="StatusText"/> from a thread-pool thread. The reported action re-checks the load generation, so
    /// a queued report can never overwrite the status of a finished, reset or superseded load.
    /// </summary>
    private sealed class InlineProgress : IProgress<int>
    {
        private readonly Action<int> _report;
        private readonly SynchronizationContext? _context;

        public InlineProgress(Action<int> report, SynchronizationContext? context = null)
        {
            _report = report;
            _context = context;
        }

        public void Report(int value)
        {
            var context = _context;
            if (context != null && !ReferenceEquals(SynchronizationContext.Current, context))
            {
                context.Post(static state =>
                {
                    var (sink, reported) = ((InlineProgress, int))state!;
                    sink._report(reported);
                }, (this, value));
            }
            else
            {
                _report(value);
            }
        }
    }

    [RelayCommand]
    private Task LoadFromServer() => LoadFromServerAsync();

    [RelayCommand]
    private Task LoadFromFiles() => LoadFromFilesAsync(RunJsonPath, EventsPath);

    /// <summary>
    /// Load the run record (<c>GET /api/v1/sim-runs/{runId}</c>) and the NDJSON event log
    /// (<c>GET /api/v1/sim-runs/{runId}/events?seed=N</c>) from the sim server. An empty seed uses the run's
    /// first seed. Errors and cancellation are reported through <see cref="ErrorText"/> / <see cref="StatusText"/>.
    /// </summary>
    public async Task<bool> LoadFromServerAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed) return false;
        var syncContext = SynchronizationContext.Current;
        ErrorText = "";
        string baseUrl = (ServerUrl ?? "").Trim();
        string runId = (RunId ?? "").Trim();
        if (runId.Length == 0)
        {
            ErrorText = LocalizationText.Get("PlaybackErrRunIdRequired", "Enter a run id (for example run_0123456789abcdef).");
            StatusText = "";
            return false;
        }
        int? seed = null;
        if (!string.IsNullOrWhiteSpace(SeedText))
        {
            if (!int.TryParse(SeedText.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) || parsed < 0)
            {
                ErrorText = LocalizationText.Get("PlaybackErrSeedInvalid", "Seed must be a non-negative integer (or empty for the first seed of the run).");
                StatusText = "";
                return false;
            }
            seed = parsed;
        }
        if (string.IsNullOrEmpty(baseUrl))
        {
            ErrorText = LocalizationText.Get("PlaybackErrServerUrlRequired", "Enter the simulation server URL (for example http://localhost:8090).");
            StatusText = "";
            return false;
        }

        // A new load supersedes any load still in flight: the old token is cancelled and its continuation can no
        // longer mutate state (IsCurrentLoad / IsLoading guards). All state writes after an await resume on the
        // captured UI context (ConfigureAwait(true)), while progress reported from reader threads is marshalled.
        CancellationTokenSource cts = BeginLoad(cancellationToken);
        StatusText = LocalizationText.Get("PlaybackStatusLoadingRun", "Loading run record...");
        try
        {
            var run = await _client.GetRunAsync(baseUrl, runId, cts.Token).ConfigureAwait(true);
            if (!IsCurrentLoad(cts)) return false;
            seed ??= run.Seeds is { Count: > 0 } ? run.Seeds[0] : (int?)null;
            double? horizon = ResolveHorizon(run);
            StatusText = LocalizationText.Format("PlaybackStatusLoadingEvents", "Loading events ({0})...",
                seed.HasValue ? "seed " + seed.Value.ToString(CultureInfo.InvariantCulture) : "default seed");
            var progress = new InlineProgress(count =>
            {
                if (IsCurrentLoad(cts))
                    StatusText = LocalizationText.Format("PlaybackStatusLoadingEventsProgress", "Loading events... {0} events", count);
            }, syncContext);
            var log = await _client.GetEventsAsync(baseUrl, runId, seed, horizon, progress, cts.Token).ConfigureAwait(true);
            if (!IsCurrentLoad(cts)) return false;
            string label = baseUrl.TrimEnd('/') + " · " + runId + (seed.HasValue ? " · seed " + seed.Value.ToString(CultureInfo.InvariantCulture) : "");
            ApplyLoaded(log, run, label, seed);
            return true;
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentLoad(cts))
                StatusText = LocalizationText.Get("PlaybackStatusCancelled", "Loading cancelled.");
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsCurrentLoad(cts))
            {
                StatusText = "";
                ErrorText = ex.Message;
            }
            return false;
        }
        finally
        {
            EndLoad(cts);
        }
    }

    /// <summary>
    /// Load a local run record JSON (optional) and events NDJSON file (required). Pass a null/empty
    /// <paramref name="runJsonPath"/> to play an event log without KPI data.
    /// </summary>
    public async Task<bool> LoadFromFilesAsync(string? runJsonPath, string eventsPath, CancellationToken cancellationToken = default)
    {
        if (_disposed) return false;
        var syncContext = SynchronizationContext.Current;
        ErrorText = "";
        RunJsonPath = runJsonPath ?? "";
        EventsPath = eventsPath ?? "";
        if (string.IsNullOrWhiteSpace(eventsPath))
        {
            ErrorText = LocalizationText.Get("PlaybackErrEventsPathRequired", "Choose an events NDJSON file (or load the run from the simulation server).");
            StatusText = "";
            return false;
        }

        CancellationTokenSource cts = BeginLoad(cancellationToken);
        StatusText = LocalizationText.Get("PlaybackStatusLoadingFiles", "Loading files...");
        try
        {
            SimRunRecord? run = null;
            if (!string.IsNullOrWhiteSpace(runJsonPath))
            {
                if (!File.Exists(runJsonPath))
                    throw new FileNotFoundException("Simulation run record file not found.", runJsonPath);
                run = SimRunRecordJson.Load(runJsonPath!);
            }
            if (!File.Exists(eventsPath))
                throw new FileNotFoundException("Events NDJSON file not found.", eventsPath);

            double? horizon = ResolveHorizon(run);
            var progress = new InlineProgress(count =>
            {
                if (IsCurrentLoad(cts))
                    StatusText = LocalizationText.Format("PlaybackStatusLoadingEventsProgress", "Loading events... {0} events", count);
            }, syncContext);
            PlaybackEventLog log;
            await using (var stream = new FileStream(eventsPath, FileMode.Open, FileAccess.Read, FileShare.Read, 65536, useAsync: true))
                log = await PlaybackEventLog.LoadAsync(stream, horizon, progress, cts.Token).ConfigureAwait(true);
            if (!IsCurrentLoad(cts)) return false;

            string label = string.IsNullOrWhiteSpace(runJsonPath)
                ? Path.GetFileName(eventsPath)
                : Path.GetFileName(runJsonPath) + " + " + Path.GetFileName(eventsPath);
            ApplyLoaded(log, run, label, seed: null);
            return true;
        }
        catch (OperationCanceledException)
        {
            if (IsCurrentLoad(cts))
                StatusText = LocalizationText.Get("PlaybackStatusCancelled", "Loading cancelled.");
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (IsCurrentLoad(cts))
            {
                StatusText = "";
                ErrorText = ex.Message;
            }
            return false;
        }
        finally
        {
            EndLoad(cts);
        }
    }

    /// <summary>Load an event log without a run record (KPI panel and bottleneck highlight stay empty).</summary>
    public Task<bool> LoadEventsOnlyAsync(string eventsPath, CancellationToken cancellationToken = default)
        => LoadFromFilesAsync(null, eventsPath, cancellationToken);

    /// <summary>
    /// Synchronous load from in-memory texts (tests, clipboard paste): optional run record JSON and required
    /// NDJSON events. Returns false and fills <see cref="ErrorText"/> on parse errors.
    /// </summary>
    public bool LoadFromJson(string? runJson, string eventsNdjson, string sourceLabel = "")
    {
        if (_disposed) return false;
        ErrorText = "";
        try
        {
            SimRunRecord? run = string.IsNullOrWhiteSpace(runJson) ? null : SimRunRecordJson.Parse(runJson!);
            double? horizon = ResolveHorizon(run);
            var log = PlaybackEventLog.LoadText(eventsNdjson, horizon);
            ApplyLoaded(log, run, sourceLabel, seed: run != null && run.Seeds is { Count: > 0 } ? run.Seeds[0] : null);
            return true;
        }
        catch (Exception ex) when (ex is InvalidDataException or SimEventFormatException or IOException)
        {
            ErrorText = ex.Message;
            StatusText = "";
            return false;
        }
    }

    private static double? ResolveHorizon(SimRunRecord? run)
    {
        var kpi = run?.Kpis?.FirstOrDefault(k => k != null && k.HorizonSec > 0);
        return kpi?.HorizonSec;
    }

    /// <summary>Build the engine for a freshly loaded log / run and refresh every derived property.</summary>
    private void ApplyLoaded(PlaybackEventLog log, SimRunRecord? run, string sourceLabel, int? seed)
    {
        StopClockAndDetachEngine();
        Run = run;
        _loadedSeed = seed;
        _loadedSource = sourceLabel ?? "";
        _log = log;
        _layout = SafeLayout();
        _engine = new PlaybackEngine(log, _layout) { Speed = Math.Clamp(SelectedSpeed, 1, 60) };
        _engine.FrameChanged += OnEngineFrameChanged;

        RecomputeBottleneck();
        RecomputeSelectedStationStats();

        IsPlaying = false;
        CurrentTime = 0;
        Duration = _engine.Duration;
        TimeText = PlaybackTime.FormatClock(0, Duration);
        CompletedUnits = 0;
        CompletedOrders = 0;
        ActiveJobCount = 0;
        RunSummaryText = BuildRunSummary();
        StatusText = LocalizationText.Format("PlaybackStatusLoaded", "Loaded {0} events · {1}", log.EventCount,
            string.IsNullOrWhiteSpace(_loadedSource) ? LocalizationText.Get("PlaybackSourceMemory", "in-memory log") : _loadedSource);
        NotifyLoadedState();

        OnEngineFrameChanged(_engine.CurrentFrame);
        StateChanged?.Invoke();
    }

    /// <summary>Clear the loaded run / log and reset playback state.</summary>
    [RelayCommand]
    public void ResetPlayback() => Reset();

    public void Reset()
    {
        // Detach any in-flight load first so its continuation (or queued progress report) cannot repopulate the
        // reset view model; the cancelled load's EndLoad observes it is no longer current and only disposes.
        CancelPendingLoad();
        IsLoading = false;
        StopClockAndDetachEngine();
        _log = null;
        Run = null;
        _loadedSeed = null;
        _loadedSource = "";
        _primaryBottleneckId = "";
        _layout = SafeLayout();
        IsPlaying = false;
        CurrentTime = 0;
        Duration = 0;
        TimeText = PlaybackTime.FormatClock(0, 0);
        CompletedUnits = 0;
        CompletedOrders = 0;
        ActiveJobCount = 0;
        RunSummaryText = "";
        StatusText = "";
        ErrorText = "";
        SelectedStationStats = null;
        SelectedStationId = null;
        NotifyLoadedState();
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Re-read the layout from the current plant / scenario (for example after entering playback mode synced the
    /// station visuals). Rebuilds the engine when a log is loaded, keeping time, play state and speed.
    /// </summary>
    public void RefreshLayout()
    {
        _layout = SafeLayout();
        if (_engine == null)
        {
            StateChanged?.Invoke();
            return;
        }
        bool wasPlaying = _engine.IsPlaying;
        double time = _engine.CurrentTime;
        var log = _engine.Log;
        StopClockAndDetachEngine();
        _engine = new PlaybackEngine(log, _layout) { Speed = Math.Clamp(SelectedSpeed, 1, 60) };
        _engine.FrameChanged += OnEngineFrameChanged;
        _engine.Seek(time);
        if (wasPlaying && _engine.Play())
        {
            IsPlaying = true;
                _clock.Start(Advance);
        }
        RecomputeBottleneck();
        RecomputeSelectedStationStats();
        StateChanged?.Invoke();
    }

    private PlaybackLayout SafeLayout()
    {
        try
        {
            return _layoutProvider() ?? PlaybackLayout.Empty;
        }
        catch
        {
            return PlaybackLayout.Empty;
        }
    }

    private void StopClockAndDetachEngine()
    {
        StopClock();
        if (_engine != null)
        {
            _engine.FrameChanged -= OnEngineFrameChanged;
            _engine.Pause();
            _engine = null;
        }
    }

    private void StopClock()
    {
        if (_clock.IsRunning) _clock.Stop();
    }

    private void NotifyLoadedState()
    {
        OnPropertyChanged(nameof(Run));
        OnPropertyChanged(nameof(HasRun));
        OnPropertyChanged(nameof(Log));
        OnPropertyChanged(nameof(Engine));
        OnPropertyChanged(nameof(CurrentFrame));
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(CanPause));
        OnPropertyChanged(nameof(MaxScrubTime));
        OnPropertyChanged(nameof(Layout));
        OnPropertyChanged(nameof(PrimaryBottleneckId));
        OnPropertyChanged(nameof(BottleneckStationIds));
        OnPropertyChanged(nameof(HasSelectedStation));
    }

    // ---------- load generation, cancellation & disposal ----------

    /// <summary>
    /// Start a new load generation: cancels and detaches any load still in flight, marks the view model loading
    /// and returns the token source that identifies this generation. The caller must pair it with
    /// <see cref="EndLoad"/> in a finally block.
    /// </summary>
    private CancellationTokenSource BeginLoad(CancellationToken cancellationToken)
    {
        CancelPendingLoad();
        var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _loadCts = cts;
        IsLoading = true;
        return cts;
    }

    /// <summary>True while <paramref name="cts"/> is the load allowed to write state (not superseded/reset/disposed).</summary>
    private bool IsCurrentLoad(CancellationTokenSource cts) => ReferenceEquals(_loadCts, cts) && IsLoading;

    private void EndLoad(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_loadCts, cts))
        {
            _loadCts = null;
            IsLoading = false;
        }
        cts.Dispose();
    }

    /// <summary>Cancel the in-flight load (if any) and detach it so its continuation cannot touch this view model's state.</summary>
    private void CancelPendingLoad()
    {
        var pending = _loadCts;
        _loadCts = null;
        if (pending == null) return;
        try
        {
            pending.Cancel();
        }
        catch (Exception ex) when (ex is ObjectDisposedException or AggregateException)
        {
            // Already finished on another thread, or a cancellation callback failed: the load is detached anyway.
        }
    }

    /// <summary>
    /// Release timers and subscriptions: stops the playback clock, detaches the engine, cancels an in-flight
    /// load and drops event subscribers so a discarded view model is not kept alive by its clock or engine.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CancelPendingLoad();
        IsLoading = false;
        StopClockAndDetachEngine();
        IsPlaying = false;
        _log = null;
        Run = null;
        FrameChanged = null;
        StateChanged = null;
        GC.SuppressFinalize(this);
    }

    // ---------- transport ----------

    /// <summary>Advance playback by the given real time (called by the clock tick; public for tests).</summary>
    public void Advance(TimeSpan elapsed)
    {
        if (_engine == null || !_engine.IsPlaying || elapsed <= TimeSpan.Zero) return;
        _engine.Step(elapsed.TotalSeconds, SelectedSpeed);
    }

    [RelayCommand]
    public void Play()
    {
        if (_engine == null || IsPlaying) return;
        if (!_engine.Play())
        {
            IsPlaying = false;
            return;
        }
        IsPlaying = true;
        _clock.Start(Advance);
    }

    [RelayCommand]
    public void Pause()
    {
        _engine?.Pause();
        StopClock();
        IsPlaying = false;
    }

    [RelayCommand]
    public void TogglePlay()
    {
        if (IsPlaying) Pause();
        else Play();
    }

    /// <summary>Jump to <paramref name="time"/> seconds (clamped to [0, Duration]).</summary>
    public void Seek(double time)
    {
        if (_engine == null)
        {
            CurrentTime = 0;
            return;
        }
        _engine.Seek(time);
    }

    private void OnEngineFrameChanged(PlaybackFrame frame)
    {
        if (_engine == null) return;
        _syncingTime = true;
        try
        {
            CurrentTime = _engine.CurrentTime;
        }
        finally
        {
            _syncingTime = false;
        }
        Duration = _engine.Duration;
        TimeText = PlaybackTime.FormatClock(CurrentTime, Duration);
        CompletedUnits = frame.CompletedUnits;
        CompletedOrders = frame.CompletedOrders;
        ActiveJobCount = frame.ActiveJobs.Count;
        bool playing = _engine.IsPlaying;
        if (IsPlaying != playing)
            IsPlaying = playing;
        if (!playing && _clock.IsRunning)
            _clock.Stop();
        FrameChanged?.Invoke(frame);
    }

    // ---------- run KPIs ----------

    private void RecomputeBottleneck()
    {
        _primaryBottleneckId = "";
        if (Run == null) return;
        int? seed = _loadedSeed ?? (Run.Seeds is { Count: > 0 } ? Run.PrimarySeed : (int?)null);
        var ranking = Run.GetBottlenecks(seed);
        var top = ranking.FirstOrDefault(b => b != null && !string.IsNullOrEmpty(b.StationId));
        if (top != null)
            _primaryBottleneckId = top.StationId;
    }

    private void RecomputeSelectedStationStats()
    {
        string? id = SelectedStationId;
        if (string.IsNullOrEmpty(id))
        {
            SelectedStationStats = null;
            return;
        }
        var station = _layout.FindStation(id);
        string title = station != null && !string.IsNullOrEmpty(station.Name) && !string.Equals(station.Name, id, StringComparison.Ordinal)
            ? $"{station.Name} [{id}]"
            : id!;
        bool isBottleneck = string.Equals(_primaryBottleneckId, id, StringComparison.Ordinal);
        string badge = isBottleneck ? LocalizationText.Get("PlaybackBottleneckBadge", "Bottleneck #1") : "";

        var aggregate = Run?.FindAggregateStation(id);
        if (aggregate != null)
        {
            SelectedStationStats = new StationKpiPanel
            {
                StationId = id!,
                Title = title,
                HasData = true,
                IsBottleneck = isBottleneck,
                BottleneckBadge = badge,
                UtilizationText = Percent(aggregate.Utilization),
                OeeText = Percent(aggregate.Oee),
                BlockedText = Percent(aggregate.BlockedFraction),
                StarvedText = Percent(aggregate.StarvedFraction),
                CompletedText = Number(aggregate.CompletedUnits)
            };
            return;
        }

        int seed = _loadedSeed ?? (Run?.Seeds is { Count: > 0 } ? Run!.PrimarySeed : 0);
        var perSeed = Run?.FindKpi(seed)?.Stations?.FirstOrDefault(s => s != null && string.Equals(s.StationId, id, StringComparison.Ordinal));
        if (perSeed != null)
        {
            SelectedStationStats = new StationKpiPanel
            {
                StationId = id!,
                Title = title,
                HasData = true,
                IsBottleneck = isBottleneck,
                BottleneckBadge = badge,
                UtilizationText = Percent(perSeed.Utilization),
                OeeText = Percent(perSeed.Oee),
                BlockedText = Percent(perSeed.BlockedFraction),
                StarvedText = Percent(perSeed.StarvedFraction),
                CompletedText = Number(perSeed.CompletedUnits)
            };
            return;
        }

        SelectedStationStats = StationKpiPanel.NoData(id!, title, isBottleneck, badge);
    }

    private static string Percent(double value)
        => double.IsFinite(value) ? value.ToString("0.0%", CultureInfo.InvariantCulture) : "–";

    private static string Number(double value)
        => double.IsFinite(value) ? value.ToString("0.#", CultureInfo.InvariantCulture) : "–";

    private string BuildRunSummary()
    {
        if (Run == null)
            return LocalizationText.Format("PlaybackEventsOnlySummary", "Events only · {0} events", _log?.EventCount ?? 0);
        int seeds = Run.Seeds is { Count: > 0 } ? Run.Seeds.Count : Run.Aggregate?.SeedCount ?? 0;
        var aggregate = Run.Aggregate;
        if (aggregate != null)
        {
            return LocalizationText.Format("PlaybackRunSummary",
                "{0} · {1} · {2} seed(s) · throughput {3:0.#} · avg utilization {4:0.0%}",
                Run.RunId, Run.ScenarioId, seeds, aggregate.ThroughputUnits, aggregate.AverageUtilization);
        }
        return LocalizationText.Format("PlaybackRunSummaryNoKpi", "{0} · {1} · {2} seed(s)", Run.RunId, Run.ScenarioId, seeds);
    }

    // ---------- localization ----------

    /// <summary>Rebuild localized legend labels and the KPI panel (call after a language change).</summary>
    public void RefreshLocalizedText()
    {
        RebuildLegend();
        RunSummaryText = BuildRunSummary();
        if (_engine != null && HasRun)
            StatusText = LocalizationText.Format("PlaybackStatusLoaded", "Loaded {0} events · {1}", _engine.Log.EventCount, _loadedSource);
        RecomputeSelectedStationStats();
    }

    private static string StateLabel(PlaybackMachineState state) => LocalizationText.Get(PlaybackScenePresenter.StateResourceKey(state), state switch
    {
        PlaybackMachineState.Setup => "Setup",
        PlaybackMachineState.Processing => "Processing",
        PlaybackMachineState.Blocked => "Blocked",
        PlaybackMachineState.Starved => "Starved",
        PlaybackMachineState.Down => "Down",
        _ => "Idle"
    });

    private void RebuildLegend()
    {
        LegendItems.Clear();
        foreach (var state in PlaybackScenePresenter.States)
        {
            var color = PlaybackScenePresenter.ColorFor(state);
            byte r = (byte)Math.Clamp(MathF.Round(color.X * 255f), 0, 255);
            byte g = (byte)Math.Clamp(MathF.Round(color.Y * 255f), 0, 255);
            byte b = (byte)Math.Clamp(MathF.Round(color.Z * 255f), 0, 255);
            string hex = $"#{r:X2}{g:X2}{b:X2}";
            LegendItems.Add(new PlaybackLegendItem(state, StateLabel(state), new SolidColorBrush(Color.FromRgb(r, g, b)), hex));
        }
    }
}
