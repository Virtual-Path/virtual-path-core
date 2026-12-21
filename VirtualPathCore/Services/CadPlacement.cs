using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>Axis-aligned world-space bounds of an object (or a selection union).</summary>
public readonly record struct Bounds3(Vector3D<float> Min, Vector3D<float> Max)
{
    public Vector3D<float> Center => new((Min.X + Max.X) * 0.5f, (Min.Y + Max.Y) * 0.5f, (Min.Z + Max.Z) * 0.5f);

    public Vector3D<float> Size => Max - Min;

    public static Bounds3 Union(Bounds3 a, Bounds3 b)
        => new(Vector3D.Min(a.Min, b.Min), Vector3D.Max(a.Max, b.Max));
}

public enum AlignEdge
{
    Min,
    Center,
    Max
}

/// <summary>CAD-style placement, alignment and distribution helpers (all offsets in world metres).</summary>
public static class CadPlacement
{
    /// <summary>World translation that puts the lowest point of the bounds on the floor (Y = 0).</summary>
    public static Vector3D<float> FloorOffset(Bounds3 bounds) => new(0f, -bounds.Min.Y, 0f);

    /// <summary>World translation that centres the bounds on the origin in XZ while keeping its height.</summary>
    public static Vector3D<float> CenterXzOffset(Bounds3 bounds) => new(-bounds.Center.X, 0f, -bounds.Center.Z);

    public static Bounds3 Union(IReadOnlyList<Bounds3> bounds)
    {
        if (bounds == null || bounds.Count == 0)
            return new Bounds3(Vector3D<float>.Zero, Vector3D<float>.Zero);
        var min = bounds[0].Min;
        var max = bounds[0].Max;
        for (int i = 1; i < bounds.Count; i++)
        {
            min = Vector3D.Min(min, bounds[i].Min);
            max = Vector3D.Max(max, bounds[i].Max);
        }
        return new Bounds3(min, max);
    }

    /// <summary>
    /// World translation for one object so its selected edge/centre on <paramref name="axis"/>
    /// (0 = X, 1 = Y, 2 = Z) matches the same edge/centre of the selection union.
    /// </summary>
    public static Vector3D<float> AlignOffset(Bounds3 item, Bounds3 union, int axis, AlignEdge edge)
    {
        float delta = EdgeValue(union, axis, edge) - EdgeValue(item, axis, edge);
        return axis switch
        {
            0 => new Vector3D<float>(delta, 0f, 0f),
            1 => new Vector3D<float>(0f, delta, 0f),
            _ => new Vector3D<float>(0f, 0f, delta)
        };
    }

    /// <summary>
    /// Offsets that keep the first and last object fixed and equalise the free space
    /// between bounding boxes along <paramref name="axis"/> (0 = X, 2 = Z).
    /// </summary>
    public static Vector3D<float>[] DistributeOffsets(IReadOnlyList<Bounds3> bounds, int axis)
    {
        var list = bounds ?? Array.Empty<Bounds3>();
        int n = list.Count;
        var offsets = new Vector3D<float>[n];
        if (n < 3)
            return offsets;

        var order = Enumerable.Range(0, n).OrderBy(i => AxisMin(list[i], axis)).ToArray();
        float firstMin = AxisMin(list[order[0]], axis);
        float lastMax = AxisMax(list[order[n - 1]], axis);
        float totalSize = order.Sum(i => AxisSize(list[i], axis));
        float gap = (lastMax - firstMin - totalSize) / (n - 1);
        float cursor = firstMin;
        foreach (int i in order)
        {
            float delta = cursor - AxisMin(list[i], axis);
            offsets[i] = axis == 0 ? new Vector3D<float>(delta, 0f, 0f)
                : axis == 2 ? new Vector3D<float>(0f, 0f, delta)
                : new Vector3D<float>(0f, delta, 0f);
            cursor += AxisSize(list[i], axis) + gap;
        }
        return offsets;
    }

    private static float EdgeValue(Bounds3 b, int axis, AlignEdge edge)
    {
        float min = AxisMin(b, axis);
        float max = AxisMax(b, axis);
        return edge switch
        {
            AlignEdge.Min => min,
            AlignEdge.Max => max,
            _ => (min + max) * 0.5f
        };
    }

    private static float AxisMin(Bounds3 b, int axis) => axis == 0 ? b.Min.X : axis == 1 ? b.Min.Y : b.Min.Z;

    private static float AxisMax(Bounds3 b, int axis) => axis == 0 ? b.Max.X : axis == 1 ? b.Max.Y : b.Max.Z;

    private static float AxisSize(Bounds3 b, int axis) => AxisMax(b, axis) - AxisMin(b, axis);
}

/// <summary>Linear and circular array maths (world metres / degrees, independent of display units).</summary>
public static class CadArrayMath
{
    public const int MaxInstances = 500;

    /// <summary>Offsets for the copies 1..count-1 of a linear array (instance 0 stays at the original).</summary>
    public static Vector3D<float>[] LinearOffsets(int count, Vector3D<float> spacing)
    {
        count = Math.Clamp(count, 0, MaxInstances);
        var offsets = new List<Vector3D<float>>(Math.Max(0, count - 1));
        for (int i = 1; i < count; i++)
            offsets.Add(spacing * i);
        return offsets.ToArray();
    }

    /// <summary>
    /// Rotation angles (radians) for copies 1..count-1 of a circular array around an axis
    /// through the world origin (0 = X, 1 = Y, 2 = Z). A full 360° turn spreads the count
    /// instances evenly over the circle (step = 360/count); a partial sweep puts the last
    /// copy exactly at <paramref name="totalAngleDegrees"/> (step = angle/(count-1)).
    /// </summary>
    public static float[] CircularCopyAngles(int count, float totalAngleDegrees)
    {
        count = Math.Clamp(count, 0, MaxInstances);
        if (count <= 1)
            return Array.Empty<float>();
        bool fullCircle = MathF.Abs(MathF.Abs(totalAngleDegrees) - 360f) < 1e-3f;
        float stepDegrees = fullCircle ? totalAngleDegrees / count : totalAngleDegrees / (count - 1);
        var angles = new float[count - 1];
        for (int i = 1; i < count; i++)
            angles[i - 1] = stepDegrees * i * MathF.PI / 180f;
        return angles;
    }

    /// <summary>Rotate a world-space point around an axis through the origin (matches Silk row-vector rotations).</summary>
    public static Vector3D<float> RotateAroundAxis(Vector3D<float> point, int axis, float radians)
    {
        float c = MathF.Cos(radians), s = MathF.Sin(radians);
        return axis switch
        {
            0 => new Vector3D<float>(point.X, point.Y * c - point.Z * s, point.Y * s + point.Z * c),
            1 => new Vector3D<float>(point.X * c + point.Z * s, point.Y, -point.X * s + point.Z * c),
            _ => new Vector3D<float>(point.X * c - point.Y * s, point.X * s + point.Y * c, point.Z)
        };
    }

    public static Vector3D<float> AxisUnit(int axis) => axis == 0 ? Vector3D<float>.UnitX : axis == 1 ? Vector3D<float>.UnitY : Vector3D<float>.UnitZ;
}
