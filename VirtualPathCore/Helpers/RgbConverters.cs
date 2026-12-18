using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace VirtualPathCore.Helpers;

/// <summary>Converts R,G,B float values (0..1) into a SolidColorBrush for the inspector swatch.</summary>
public sealed class RgbToBrushConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values == null || values.Count < 3) return Brushes.Gray;
        byte r = ToByte(values[0]);
        byte g = ToByte(values[1]);
        byte b = ToByte(values[2]);
        return new SolidColorBrush(Color.FromRgb(r, g, b));
    }

    private static byte ToByte(object? value) => (byte)Math.Clamp(MathF.Round(ToFloat(value) * 255f), 0f, 255f);

    private static float ToFloat(object? value) => value switch
    {
        float f => f,
        double d => (float)d,
        decimal m => (float)m,
        _ => 0f
    };
}

/// <summary>Converts R,G,B float values (0..1) into an uppercase hexadecimal color string.</summary>
public sealed class RgbToHexConverter : IMultiValueConverter
{
    public object? Convert(IList<object?> values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values == null || values.Count < 3) return "#000000";
        byte r = ToByte(values[0]);
        byte g = ToByte(values[1]);
        byte b = ToByte(values[2]);
        return $"#{r:X2}{g:X2}{b:X2}";
    }

    private static byte ToByte(object? value)
    {
        float f = value switch
        {
            float v => v,
            double d => (float)d,
            decimal m => (float)m,
            _ => 0f
        };
        return (byte)Math.Clamp(MathF.Round(f * 255f), 0f, 255f);
    }
}
