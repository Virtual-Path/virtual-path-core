using System;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>One dimension line with endpoint tick direction for the selected-object size overlay.</summary>
public sealed record DimensionLine(Vector3D<float> A, Vector3D<float> B, Vector3D<float> Midpoint, Vector3D<float> TickDirection, int Axis);

/// <summary>
/// Computes the three CAD-style dimension lines (width X, height Y, depth Z) around a bounding box.
/// Shared by the renderer (line drawing) and the viewport overlay (labels) so both stay aligned.
/// </summary>
public static class DimensionGeometry
{
    public static DimensionLine[] ForBounds(Bounds3 bounds)
    {
        var size = bounds.Size;
        float maxDim = MathF.Max(size.X, MathF.Max(size.Y, MathF.Max(size.Z, 0.001f)));
        float offset = MathF.Max(0.04f, maxDim * 0.12f);
        float tick = MathF.Max(0.015f, maxDim * 0.05f);

        // X (width): along the front-bottom edge, pushed towards +Z.
        var xA = new Vector3D<float>(bounds.Min.X, bounds.Min.Y, bounds.Max.Z + offset);
        var xB = new Vector3D<float>(bounds.Max.X, bounds.Min.Y, bounds.Max.Z + offset);
        // Y (height): along the left-front edge, pushed towards -X.
        var yA = new Vector3D<float>(bounds.Min.X - offset, bounds.Min.Y, bounds.Max.Z);
        var yB = new Vector3D<float>(bounds.Min.X - offset, bounds.Max.Y, bounds.Max.Z);
        // Z (depth): along the right-bottom edge, pushed towards +X.
        var zA = new Vector3D<float>(bounds.Max.X + offset, bounds.Min.Y, bounds.Min.Z);
        var zB = new Vector3D<float>(bounds.Max.X + offset, bounds.Min.Y, bounds.Max.Z);

        return new[]
        {
            new DimensionLine(xA, xB, (xA + xB) * 0.5f, Vector3D<float>.UnitZ * tick, 0),
            new DimensionLine(yA, yB, (yA + yB) * 0.5f, Vector3D<float>.UnitX * tick, 1),
            new DimensionLine(zA, zB, (zA + zB) * 0.5f, Vector3D<float>.UnitX * tick, 2)
        };
    }
}
