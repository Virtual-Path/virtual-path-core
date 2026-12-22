using System;
using System.Collections.Generic;
using System.Linq;

namespace VirtualPathCore.Services;

/// <summary>Machine-vision lens parameters: focal length and sensor size (both in millimetres).</summary>
public readonly record struct LensSpec(float FocalLengthMm, float SensorWidthMm, float SensorHeightMm)
{
    public float HorizontalFovDegrees => ToDegrees(2.0 * Math.Atan(SensorWidthMm / (2.0 * FocalLengthMm)));
    public float VerticalFovDegrees => ToDegrees(2.0 * Math.Atan(SensorHeightMm / (2.0 * FocalLengthMm)));

    public float DiagonalFovDegrees
    {
        get
        {
            double diagonal = Math.Sqrt(SensorWidthMm * SensorWidthMm + SensorHeightMm * SensorHeightMm);
            return ToDegrees(2.0 * Math.Atan(diagonal / (2.0 * FocalLengthMm)));
        }
    }

    public LensSpec Clamp() => new(
        Math.Clamp(FocalLengthMm, 1f, 500f),
        Math.Clamp(SensorWidthMm, 0.5f, 200f),
        Math.Clamp(SensorHeightMm, 0.5f, 200f));

    /// <summary>Focal length (mm) that yields the given vertical field of view for a sensor height.</summary>
    public static float FocalLengthForVerticalFov(float verticalFovDegrees, float sensorHeightMm)
    {
        float half = Math.Clamp(verticalFovDegrees, 1f, 170f) * MathF.PI / 360f;
        return sensorHeightMm / (2f * MathF.Tan(half));
    }

    private static float ToDegrees(double radians) => (float)(radians * 180.0 / Math.PI);
}

/// <summary>Common machine-vision sensor formats.</summary>
public sealed record SensorPreset(string Id, string LabelKey, float WidthMm, float HeightMm);

public static class LensPresets
{
    public static IReadOnlyList<SensorPreset> Sensors { get; } = new[]
    {
        new SensorPreset("1/2.8", "LensSensor1_2_8", 5.6f, 4.2f),
        new SensorPreset("1/1.8", "LensSensor1_1_8", 7.2f, 5.4f),
        new SensorPreset("2/3", "LensSensor2_3", 8.8f, 6.6f),
        new SensorPreset("1", "LensSensor1", 12.8f, 9.6f)
    };

    public static SensorPreset? Find(string? id) =>
        string.IsNullOrWhiteSpace(id) ? null : Sensors.FirstOrDefault(s => string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
}
