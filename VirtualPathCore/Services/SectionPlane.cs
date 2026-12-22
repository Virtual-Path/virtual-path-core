using System;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>
/// Live section (clipping) plane for the 3D viewport. The plane is axis-aligned and passes
/// through <c>axisUnit * Offset</c>; geometry on the positive side of <see cref="Normal"/> is
/// discarded in the PBR fragment shader. Flip swaps the discarded side.
/// </summary>
public readonly record struct SectionPlaneState(bool Enabled, int Axis, float Offset, bool Flip)
{
    public Vector3D<float> Normal
    {
        get
        {
            var unit = Axis switch { 0 => Vector3D<float>.UnitX, 1 => Vector3D<float>.UnitY, _ => Vector3D<float>.UnitZ };
            return Flip ? -unit : unit;
        }
    }

    /// <summary>Shader uniform (normal.xyz, d) for <c>dot(worldPos, normal) + d &gt; 0 → discard</c>.</summary>
    public Vector4D<float> ClipVector
    {
        get
        {
            var n = Normal;
            float d = -Offset * (Flip ? -1f : 1f);
            return new Vector4D<float>(n.X, n.Y, n.Z, d);
        }
    }

    /// <summary>True when a world-space point lies on the discarded side of the plane.</summary>
    public bool IsClipped(Vector3D<float> point)
    {
        if (!Enabled) return false;
        var clip = ClipVector;
        return point.X * clip.X + point.Y * clip.Y + point.Z * clip.Z + clip.W > 0f;
    }

    /// <summary>World position of the plane centre along its axis.</summary>
    public Vector3D<float> Origin
    {
        get
        {
            var unit = Axis switch { 0 => Vector3D<float>.UnitX, 1 => Vector3D<float>.UnitY, _ => Vector3D<float>.UnitZ };
            return unit * Offset;
        }
    }
}
