using System;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Services;

/// <summary>
/// Default footprint and placement helpers for stations created from the equipment library.
/// All values are millimetres / degrees in the Scenario v1 convention (Y-up, rotY counter-clockwise from above).
/// </summary>
public static class PlantStationPlacement
{
    /// <summary>
    /// Footprint copied from a library model (<c>width</c>, <c>depth</c>, <c>clearance</c>); falls back to
    /// 1 m × 1 m with zero clearance when the model is unknown or has no usable size.
    /// </summary>
    public static StationFootprint DefaultFootprint(EquipmentModelDefinition? model)
    {
        float modelWidth = model?.Footprint?.Width ?? 0f;
        float modelDepth = model?.Footprint?.Depth ?? 0f;
        float width = modelWidth > 0f ? modelWidth : StationFootprint.DefaultWidth;
        float depth = modelDepth > 0f ? modelDepth : StationFootprint.DefaultDepth;
        float clearance = model != null && model.Clearance > 0f ? model.Clearance : 0f;
        return StationFootprint.Create(width, depth, clearance);
    }

    /// <summary>
    /// Next default station position (mm) when appending to <paramref name="line"/>: directly beside the last
    /// station along +X, at the same Z and floor elevation, separated by the sum of both clearances. The previous
    /// station's extent along X takes its rotation Y into account. An empty line starts at the origin.
    /// </summary>
    public static Vector3D<float> NextPosition(PlantLine? line, float width, float depth, float clearance)
    {
        var stations = line?.Stations;
        var previous = stations is { Count: > 0 } ? stations[^1] : null;
        if (previous == null)
            return Vector3D<float>.Zero;

        float prevWidth = previous.Footprint?.Width > 0f ? previous.Footprint.Width : 0f;
        float prevDepth = previous.Footprint?.Depth > 0f ? previous.Footprint.Depth : prevWidth;
        float prevClearance = MathF.Max(0f, previous.Footprint?.Clearance ?? 0f);
        float rotRad = (previous.Transform?.RotY ?? 0f) * MathF.PI / 180f;
        float extentX = MathF.Abs(MathF.Cos(rotRad)) * prevWidth + MathF.Abs(MathF.Sin(rotRad)) * prevDepth;
        float gap = MathF.Max(0f, clearance) + prevClearance;
        var pos = previous.Transform?.Pos ?? Vector3D<float>.Zero;
        return new Vector3D<float>(
            pos.X + extentX * 0.5f + gap + MathF.Max(0f, width) * 0.5f,
            0f,
            pos.Z);
    }
}
