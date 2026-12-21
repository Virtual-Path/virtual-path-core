using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using VirtualPathCore.Services;

namespace VirtualPathCore.Controls;

/// <summary>
/// Timeline ruler with playhead, second ticks and per-property keyframe tracks
/// (Position / Rotation / Scale). Keyframes can be dragged to retime them and
/// the playhead snaps magnetically to nearby keyframes while scrubbing.
/// </summary>
public sealed class TimelineControl : Control
{
    public static readonly StyledProperty<double> TimeProperty =
        AvaloniaProperty.Register<TimelineControl, double>(nameof(Time), 0.0, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MaxTimeProperty =
        AvaloniaProperty.Register<TimelineControl, double>(nameof(MaxTime), 10.0);

    public static readonly StyledProperty<IReadOnlyList<double>?> PositionKeyframesProperty =
        AvaloniaProperty.Register<TimelineControl, IReadOnlyList<double>?>(nameof(PositionKeyframes));

    public static readonly StyledProperty<IReadOnlyList<double>?> RotationKeyframesProperty =
        AvaloniaProperty.Register<TimelineControl, IReadOnlyList<double>?>(nameof(RotationKeyframes));

    public static readonly StyledProperty<IReadOnlyList<double>?> ScaleKeyframesProperty =
        AvaloniaProperty.Register<TimelineControl, IReadOnlyList<double>?>(nameof(ScaleKeyframes));

    public static readonly StyledProperty<string> PositionLabelProperty =
        AvaloniaProperty.Register<TimelineControl, string>(nameof(PositionLabel), "Pos");

    public static readonly StyledProperty<string> RotationLabelProperty =
        AvaloniaProperty.Register<TimelineControl, string>(nameof(RotationLabel), "Rot");

    public static readonly StyledProperty<string> ScaleLabelProperty =
        AvaloniaProperty.Register<TimelineControl, string>(nameof(ScaleLabel), "Scale");

    public static readonly StyledProperty<bool> SnapToKeyframesProperty =
        AvaloniaProperty.Register<TimelineControl, bool>(nameof(SnapToKeyframes), true);

    private const double TrackLeft = 58;
    private const double TrackRight = 14;
    private const double RulerY = 16;
    private static readonly double[] LaneY = { 58, 82, 106 };
    private static readonly string[] DefaultLabels = { "Pos", "Rot", "Scale" };

    private bool _draggingPlayhead;
    private bool _draggingKey;
    private int _dragLane;
    private double _dragOldTime;
    private double _dragTime;

    static TimelineControl()
    {
        AffectsRender<TimelineControl>(TimeProperty, MaxTimeProperty,
            PositionKeyframesProperty, RotationKeyframesProperty, ScaleKeyframesProperty,
            PositionLabelProperty, RotationLabelProperty, ScaleLabelProperty);
    }

    public TimelineControl()
    {
        ClipToBounds = true;
        Loaded += (_, _) => ThemeService.Instance.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeService.Instance.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged() => InvalidateVisual();

    /// <summary>Raised when a keyframe is dragged to a new time: (oldTime, newTime).</summary>
    public event Action<double, double>? KeyframeMoved;

    public double Time
    {
        get => GetValue(TimeProperty);
        set => SetValue(TimeProperty, value);
    }

    public double MaxTime
    {
        get => GetValue(MaxTimeProperty);
        set => SetValue(MaxTimeProperty, value);
    }

    public IReadOnlyList<double>? PositionKeyframes
    {
        get => GetValue(PositionKeyframesProperty);
        set => SetValue(PositionKeyframesProperty, value);
    }

    public IReadOnlyList<double>? RotationKeyframes
    {
        get => GetValue(RotationKeyframesProperty);
        set => SetValue(RotationKeyframesProperty, value);
    }

    public IReadOnlyList<double>? ScaleKeyframes
    {
        get => GetValue(ScaleKeyframesProperty);
        set => SetValue(ScaleKeyframesProperty, value);
    }

    public string PositionLabel
    {
        get => GetValue(PositionLabelProperty);
        set => SetValue(PositionLabelProperty, value);
    }

    public string RotationLabel
    {
        get => GetValue(RotationLabelProperty);
        set => SetValue(RotationLabelProperty, value);
    }

    public string ScaleLabel
    {
        get => GetValue(ScaleLabelProperty);
        set => SetValue(ScaleLabelProperty, value);
    }

    public bool SnapToKeyframes
    {
        get => GetValue(SnapToKeyframesProperty);
        set => SetValue(SnapToKeyframesProperty, value);
    }

    private static IBrush Resource(string key, IBrush fallback)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush ? brush : fallback;

    private double TrackWidth => Math.Max(1, Bounds.Width - TrackLeft - TrackRight);

    private double TimeToX(double time)
    {
        double max = Math.Max(0.001, MaxTime);
        return TrackLeft + Math.Clamp(time / max, 0, 1) * TrackWidth;
    }

    private double XToTime(double x)
    {
        double max = Math.Max(0.001, MaxTime);
        return Math.Clamp((x - TrackLeft) / TrackWidth, 0, 1) * max;
    }

    private IReadOnlyList<double>? LaneKeyframes(int lane) => lane switch
    {
        0 => PositionKeyframes,
        1 => RotationKeyframes,
        _ => ScaleKeyframes
    };

    private string LaneLabel(int lane) => lane switch
    {
        0 => string.IsNullOrEmpty(PositionLabel) ? DefaultLabels[0] : PositionLabel,
        1 => string.IsNullOrEmpty(RotationLabel) ? DefaultLabels[1] : RotationLabel,
        _ => string.IsNullOrEmpty(ScaleLabel) ? DefaultLabels[2] : ScaleLabel
    };

    private (double Time, int Lane)? HitKeyframe(Point p)
    {
        (double Time, int Lane)? best = null;
        double bestDx = 8;
        for (int lane = 0; lane < 3; lane++)
        {
            if (Math.Abs(p.Y - LaneY[lane]) > 10) continue;
            var keys = LaneKeyframes(lane);
            if (keys == null) continue;
            foreach (var t in keys)
            {
                double dx = Math.Abs(p.X - TimeToX(t));
                if (dx <= bestDx)
                {
                    bestDx = dx;
                    best = (t, lane);
                }
            }
        }
        return best;
    }

    private double SnapPlayheadTime(double time)
    {
        if (SnapToKeyframes)
        {
            double x = TimeToX(time);
            double bestPx = 8;
            double bestTime = 0;
            bool found = false;
            for (int lane = 0; lane < 3; lane++)
            {
                var keys = LaneKeyframes(lane);
                if (keys == null) continue;
                foreach (var t in keys)
                {
                    double dx = Math.Abs(TimeToX(t) - x);
                    if (dx <= bestPx)
                    {
                        bestPx = dx;
                        bestTime = t;
                        found = true;
                    }
                }
            }
            if (found) return bestTime;
        }
        return Math.Round(time, 2);
    }

    private double SnapKeyframeTime(double time)
        => Math.Clamp(Math.Round(time / 0.1) * 0.1, 0, Math.Max(0.001, MaxTime));

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        var accent = Resource("AccentBlueBrush", Brushes.DodgerBlue);
        var green = Resource("AccentGreenBrush", Brushes.LimeGreen);
        var orange = Resource("AccentOrangeBrush", Brushes.Orange);
        var track = Resource("BorderStrongBrush", Brushes.Gray);
        var textBrush = Resource("TextTertiaryBrush", Brushes.Gray);
        var surface = Resource("InputBgBrush", Brushes.Black);
        var pill = Resource("FillSubtleBrush", Brushes.Transparent);
        var typeface = new Typeface("Inter, Segoe UI");
        double max = Math.Max(0.001, MaxTime);

        // Lane backgrounds
        double laneWidth = w - TrackLeft - TrackRight + 8;
        for (int lane = 0; lane < 3; lane++)
            context.DrawRectangle(surface, null, new RoundedRect(new Rect(TrackLeft - 4, LaneY[lane] - 9, laneWidth, 18), 9));

        // Ruler ticks + labels
        for (int second = 0; second <= (int)Math.Floor(max + 1e-6); second++)
        {
            double x = TimeToX(second);
            bool major = second % 2 == 0;
            context.DrawLine(new Pen(track, 1), new Point(x, RulerY - (major ? 5 : 3)), new Point(x, RulerY + (major ? 5 : 3)));
            if (major)
            {
                var label = new FormattedText($"{second}s", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush);
                context.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, TrackLeft - 8, w - label.Width - 2), RulerY + 8));
            }
        }

        // Lane labels + keyframe diamonds
        var laneBrushes = new[] { accent, green, orange };
        for (int lane = 0; lane < 3; lane++)
        {
            var label = new FormattedText(LaneLabel(lane), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 9.5, textBrush);
            context.DrawText(label, new Point(Math.Max(2, TrackLeft - 10 - label.Width), LaneY[lane] - label.Height / 2));

            var keys = LaneKeyframes(lane);
            if (keys == null) continue;
            double cy = LaneY[lane];
            foreach (double key in keys)
            {
                bool isDragged = _draggingKey && lane == _dragLane && Math.Abs(key - _dragOldTime) < 0.001;
                double x = TimeToX(isDragged ? _dragTime : key);
                var diamond = new StreamGeometry();
                using (var g = diamond.Open())
                {
                    g.BeginFigure(new Point(x, cy - 5), true);
                    g.LineTo(new Point(x + 5, cy));
                    g.LineTo(new Point(x, cy + 5));
                    g.LineTo(new Point(x - 5, cy));
                    g.EndFigure(true);
                }
                context.DrawGeometry(isDragged ? Brushes.White : laneBrushes[lane], new Pen(surface, 1.2), diamond);
            }
        }

        // Playhead
        double px = TimeToX(Time);
        context.DrawLine(new Pen(accent, 1.6), new Point(px, 4), new Point(px, LaneY[2] + 10));
        context.DrawEllipse(accent, null, new Point(px, 8), 4, 4);
        var timeLabel = new FormattedText($"{Time:0.00}s", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, Resource("TextSecondaryBrush", Brushes.Gray));
        const double pillW = 46;
        double pillX = Math.Clamp(px - pillW / 2, 2, Math.Max(2, w - pillW - 2));
        context.DrawRectangle(pill, null, new RoundedRect(new Rect(pillX, 0, pillW, 15), 7));
        context.DrawText(timeLabel, new Point(pillX + (pillW - timeLabel.Width) / 2, 2));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var pos = e.GetPosition(this);

        var hit = HitKeyframe(pos);
        if (hit != null)
        {
            _draggingKey = true;
            _draggingPlayhead = false;
            _dragLane = hit.Value.Lane;
            _dragOldTime = hit.Value.Time;
            _dragTime = hit.Value.Time;
            e.Pointer.Capture(this);
            e.Handled = true;
            return;
        }

        _draggingPlayhead = true;
        _draggingKey = false;
        e.Pointer.Capture(this);
        Time = SnapPlayheadTime(XToTime(pos.X));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_draggingKey)
        {
            _dragTime = SnapKeyframeTime(XToTime(e.GetPosition(this).X));
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!_draggingPlayhead) return;
        Time = SnapPlayheadTime(XToTime(e.GetPosition(this).X));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_draggingKey)
        {
            _draggingKey = false;
            e.Pointer.Capture(null);
            if (Math.Abs(_dragTime - _dragOldTime) > 0.001)
            {
                KeyframeMoved?.Invoke(_dragOldTime, _dragTime);
            }
            else
            {
                // A plain click on a keyframe jumps the playhead to it.
                Time = _dragOldTime;
            }
            InvalidateVisual();
            e.Handled = true;
            return;
        }
        if (!_draggingPlayhead) return;
        _draggingPlayhead = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }
}
