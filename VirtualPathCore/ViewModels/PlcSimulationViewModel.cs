using System;
using VirtualPathCore.Services;

namespace VirtualPathCore.ViewModels;

/// <summary>
/// Playback state machine for the PLC 3D simulation window: owns the timeline position, play/pause,
/// speed multiplier and scan stepping, and ticks through an <see cref="IPlaybackClock"/> (the Avalonia
/// timer in the app, a manual clock in tests). Pure .NET with no UI dependencies.
/// </summary>
public sealed class PlcSimulationViewModel : IDisposable
{
    private readonly IPlaybackClock _clock;
    private PlcPlaybackEngine? _engine;
    private double _timeMs;
    private double _speed = 1.0;
    private bool _isPlaying;
    private bool _disposed;

    /// <summary>Raised whenever the timeline position changed (Load / Seek / Advance).</summary>
    public event Action<PlcPlaybackFrame>? FrameChanged;

    /// <summary>Raised when play/pause, speed, loaded scenario or duration changes.</summary>
    public event Action? StateChanged;

    public PlcSimulationViewModel(IPlaybackClock? clock = null)
    {
        _clock = clock ?? new AvaloniaPlaybackClock();
    }

    public PlcPlaybackEngine? Engine => _engine;
    public bool HasScenario => _engine != null;
    public double DurationMs => _engine?.DurationMs ?? 0.0;
    public double ScanCycleMs => _engine?.ScanCycleMs ?? 0.0;
    public int ScanCount => _engine?.ScanCount ?? 0;
    public double TimeMs => _timeMs;
    public double Speed => _speed;
    public bool IsPlaying => _isPlaying;
    public bool IsAtEnd => _engine != null && _timeMs >= DurationMs - 1e-6;
    public PlcPlaybackFrame? CurrentFrame { get; private set; }

    /// <summary>Stops any playback and loads a new engine, rewinding to t = 0 and emitting the first frame.</summary>
    public void Load(PlcPlaybackEngine engine)
    {
        ArgumentNullException.ThrowIfNull(engine);
        StopClock();
        _engine = engine;
        _timeMs = 0.0;
        _isPlaying = false;
        RefreshFrame();
        StateChanged?.Invoke();
    }

    /// <summary>Unloads the current scenario and clears the frame.</summary>
    public void Clear()
    {
        StopClock();
        _engine = null;
        _timeMs = 0.0;
        _isPlaying = false;
        CurrentFrame = null;
        StateChanged?.Invoke();
    }

    /// <summary>Starts (or resumes) playback; playing from the end restarts at t = 0.</summary>
    public void Play()
    {
        if (_engine == null || _isPlaying)
            return;
        if (IsAtEnd)
        {
            _timeMs = 0.0;
            RefreshFrame();
        }
        _isPlaying = true;
        _clock.Start(Advance);
        StateChanged?.Invoke();
    }

    public void Pause()
    {
        if (!_isPlaying)
            return;
        StopClock();
        _isPlaying = false;
        StateChanged?.Invoke();
    }

    public void TogglePlay()
    {
        if (_isPlaying) Pause();
        else Play();
    }

    /// <summary>Jumps to <paramref name="timeMs"/> (clamped to the run duration) without changing play/pause state.</summary>
    public void Seek(double timeMs)
    {
        if (_engine == null)
            return;
        _timeMs = Math.Clamp(timeMs, 0.0, DurationMs);
        RefreshFrame();
    }

    public void SetSpeed(double speed)
    {
        double clamped = Math.Clamp(speed, 0.05, 64.0);
        if (Math.Abs(clamped - _speed) < 1e-9)
            return;
        _speed = clamped;
        StateChanged?.Invoke();
    }

    public void Restart() => Seek(0.0);

    /// <summary>Pauses and jumps forward by one scan cycle (clamped to the end).</summary>
    public void StepScan()
    {
        if (_engine == null)
            return;
        if (_isPlaying)
            Pause();
        Seek(Math.Min(DurationMs, _timeMs + ScanCycleMs));
    }

    /// <summary>Advances the timeline by real wall time scaled by <see cref="Speed"/>; auto-pauses at the end.</summary>
    public void Advance(TimeSpan elapsed)
    {
        if (_engine == null || !_isPlaying)
            return;
        double deltaMs = Math.Max(0.0, elapsed.TotalSeconds * 1000.0 * _speed);
        if (deltaMs <= 0)
            return;
        double next = _timeMs + deltaMs;
        bool ended = next >= DurationMs - 1e-9;
        _timeMs = Math.Min(DurationMs, next);
        RefreshFrame();
        if (ended)
        {
            StopClock();
            _isPlaying = false;
            StateChanged?.Invoke();
        }
    }

    private void RefreshFrame()
    {
        if (_engine == null)
        {
            CurrentFrame = null;
            return;
        }
        PlcPlaybackFrame frame = _engine.FrameAt(_timeMs);
        CurrentFrame = frame;
        FrameChanged?.Invoke(frame);
    }

    private void StopClock()
    {
        if (_clock.IsRunning)
            _clock.Stop();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _isPlaying = false;
        StopClock();
        _clock.Stop();
    }
}
