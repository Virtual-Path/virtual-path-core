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

/// <summary>Compact timeline ruler with playhead, second ticks and keyframe markers.</summary>
public sealed class TimelineControl : Control
{
    public static readonly StyledProperty<double> TimeProperty =
        AvaloniaProperty.Register<TimelineControl, double>(nameof(Time), 0.0, defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<double> MaxTimeProperty =
        AvaloniaProperty.Register<TimelineControl, double>(nameof(MaxTime), 10.0);

    public static readonly StyledProperty<IReadOnlyList<double>?> KeyframesProperty =
        AvaloniaProperty.Register<TimelineControl, IReadOnlyList<double>?>(nameof(Keyframes));

    private const double PadX = 14;
    private const double TrackY = 34;
    private bool _dragging;

    static TimelineControl()
    {
        AffectsRender<TimelineControl>(TimeProperty, MaxTimeProperty, KeyframesProperty);
    }

    public TimelineControl()
    {
        ClipToBounds = true;
        Loaded += (_, _) => ThemeService.Instance.ThemeChanged += OnThemeChanged;
        Unloaded += (_, _) => ThemeService.Instance.ThemeChanged -= OnThemeChanged;
    }

    private void OnThemeChanged() => InvalidateVisual();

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

    public IReadOnlyList<double>? Keyframes
    {
        get => GetValue(KeyframesProperty);
        set => SetValue(KeyframesProperty, value);
    }

    private static IBrush Resource(string key, IBrush fallback)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush ? brush : fallback;

    private double TimeToX(double time)
    {
        double width = Math.Max(1, Bounds.Width - PadX * 2);
        double max = Math.Max(0.001, MaxTime);
        return PadX + Math.Clamp(time / max, 0, 1) * width;
    }

    private double XToTime(double x)
    {
        double width = Math.Max(1, Bounds.Width - PadX * 2);
        return Math.Clamp((x - PadX) / width, 0, 1) * Math.Max(0.001, MaxTime);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        double w = Bounds.Width, h = Bounds.Height;
        if (w <= 4 || h <= 4) return;

        var accent = Resource("AccentBlueBrush", Brushes.DodgerBlue);
        var track = Resource("BorderStrongBrush", Brushes.Gray);
        var textBrush = Resource("TextTertiaryBrush", Brushes.Gray);
        var surface = Resource("InputBgBrush", Brushes.Black);
        var pill = Resource("FillSubtleBrush", Brushes.Transparent);

        // Track background
        context.DrawRectangle(surface, null, new RoundedRect(new Rect(PadX - 4, TrackY - 9, w - PadX * 2 + 8, 18), 9));

        // Ticks + labels
        double max = Math.Max(0.001, MaxTime);
        var typeface = new Typeface("Inter, Segoe UI");
        for (int second = 0; second <= (int)Math.Floor(max + 1e-6); second++)
        {
            double x = TimeToX(second);
            bool major = second % 2 == 0;
            context.DrawLine(new Pen(track, 1), new Point(x, TrackY - (major ? 5 : 3)), new Point(x, TrackY + (major ? 5 : 3)));
            if (major)
            {
                var label = new FormattedText($"{second}s", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, textBrush);
                context.DrawText(label, new Point(x - label.Width / 2, TrackY + 12));
            }
        }

        // Keyframes
        if (Keyframes != null)
        {
            foreach (double key in Keyframes)
            {
                double x = TimeToX(key);
                var diamond = new StreamGeometry();
                using (var g = diamond.Open())
                {
                    g.BeginFigure(new Point(x, TrackY - 6), true);
                    g.LineTo(new Point(x + 6, TrackY));
                    g.LineTo(new Point(x, TrackY + 6));
                    g.LineTo(new Point(x - 6, TrackY));
                    g.EndFigure(true);
                }
                context.DrawGeometry(accent, new Pen(surface, 1.5), diamond);
            }
        }

        // Playhead
        double px = TimeToX(Time);
        context.DrawLine(new Pen(accent, 1.6), new Point(px, TrackY - 20), new Point(px, TrackY + 9));
        context.DrawEllipse(accent, null, new Point(px, TrackY - 20), 4.5, 4.5);
        context.DrawRectangle(pill, null, new RoundedRect(new Rect(px - 22, 2, 44, 15), 7));
        var timeLabel = new FormattedText($"{Time:0.00}s", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10, Resource("TextSecondaryBrush", Brushes.Gray));
        context.DrawText(timeLabel, new Point(px - timeLabel.Width / 2, 4));
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _dragging = true;
        e.Pointer.Capture(this);
        Time = XToTime(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        Time = XToTime(e.GetPosition(this).X);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }
}
