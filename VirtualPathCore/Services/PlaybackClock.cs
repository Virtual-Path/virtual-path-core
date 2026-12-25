using System;
using System.Diagnostics;
using Avalonia.Threading;

namespace VirtualPathCore.Services;

/// <summary>
/// Abstraction of the real-time tick source used by <see cref="ViewModels.PlaybackViewModel"/>: passes the
/// elapsed wall time since the previous tick. Tests inject a manual implementation and call the callback directly.
/// </summary>
public interface IPlaybackClock
{
    bool IsRunning { get; }

    /// <summary>Start (or restart) ticking with the elapsed time between ticks.</summary>
    void Start(Action<TimeSpan> onTick);

    void Stop();
}

/// <summary>Avalonia <see cref="DispatcherTimer"/>-driven clock (about 30 ticks per second) using a <see cref="Stopwatch"/> for elapsed time.</summary>
public sealed class AvaloniaPlaybackClock : IPlaybackClock
{
    private readonly TimeSpan _interval;
    private DispatcherTimer? _timer;
    private Stopwatch? _watch;
    private TimeSpan _last;
    private Action<TimeSpan>? _onTick;

    public AvaloniaPlaybackClock(TimeSpan? interval = null)
    {
        _interval = interval ?? TimeSpan.FromMilliseconds(33);
    }

    public bool IsRunning => _timer?.IsEnabled == true;

    public void Start(Action<TimeSpan> onTick)
    {
        Stop();
        _onTick = onTick ?? throw new ArgumentNullException(nameof(onTick));
        _timer ??= new DispatcherTimer();
        _timer.Interval = _interval;
        _timer.Tick -= OnTimerTick;
        _timer.Tick += OnTimerTick;
        _last = TimeSpan.Zero;
        _watch = Stopwatch.StartNew();
        _timer.Start();
    }

    public void Stop()
    {
        if (_timer != null)
        {
            _timer.Tick -= OnTimerTick;
            _timer.Stop();
        }
        _onTick = null;
        _watch = null;
    }

    private void OnTimerTick(object? sender, EventArgs e)
    {
        if (_onTick == null || _watch == null) return;
        var now = _watch.Elapsed;
        var delta = now - _last;
        _last = now;
        if (delta > TimeSpan.Zero)
            _onTick(delta);
    }
}
