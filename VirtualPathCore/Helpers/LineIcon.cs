using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace VirtualPathCore.Helpers;

/// <summary>
/// SF Symbols-like stroked vector icon. Path data lives in a 24x24 box and is
/// scaled to the control bounds. <see cref="ForegroundProperty"/> is the shared
/// <see cref="TextElement.ForegroundProperty"/> (registered as an owner), so an icon inherits the
/// ambient text/foreground colour of its parent button or text element in both Dark and Light themes
/// instead of falling back to a hard-coded white that vanishes on light surfaces.
/// </summary>
public sealed class LineIcon : Control
{
    public static readonly StyledProperty<Geometry?> DataProperty =
        AvaloniaProperty.Register<LineIcon, Geometry?>(nameof(Data));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<LineIcon>();

    public static readonly StyledProperty<double> StrokeThicknessProperty =
        AvaloniaProperty.Register<LineIcon, double>(nameof(StrokeThickness), 1.9);

    static LineIcon()
    {
        AffectsRender<LineIcon>(DataProperty, ForegroundProperty, StrokeThicknessProperty);
    }

    public Geometry? Data
    {
        get => GetValue(DataProperty);
        set => SetValue(DataProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public double StrokeThickness
    {
        get => GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var data = Data;
        if (data == null || Bounds.Width <= 0 || Bounds.Height <= 0)
            return;
        double scale = Math.Min(Bounds.Width, Bounds.Height) / 24.0;
        double offsetX = (Bounds.Width - 24.0 * scale) * 0.5;
        double offsetY = (Bounds.Height - 24.0 * scale) * 0.5;
        var pen = new Pen(Foreground ?? Brushes.White,
            Math.Max(0.6, StrokeThickness * Math.Min(1.0, scale * 1.4)),
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(offsetX, offsetY)))
        {
            context.DrawGeometry(null, pen, data);
        }
    }
}
