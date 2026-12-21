using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Pure math helpers shared by gizmo rendering, hit testing and drag updates.
/// Kept free of Avalonia/OpenGL types so the behaviour can be unit tested.
/// </summary>
public static class GizmoMath
{
    /// <summary>Translation snap increment in world units.</summary>
    public const float TranslateSnap = 0.25f;

    /// <summary>Rotation snap increment in degrees.</summary>
    public const float RotateSnapDegrees = 15f;

    /// <summary>Scale snap increment applied to the resulting scale component.</summary>
    public const float ScaleSnap = 0.1f;

    public const float MinScaleFactor = 0.05f;
    public const float MaxScaleFactor = 100f;

    /// <summary>Plane handle square in gizmo units (the axis arrows are 0.5 long).</summary>
    public const float PlaneInner = 0.22f;
    public const float PlaneOuter = 0.42f;

    /// <summary>Snap a value to the nearest multiple of <paramref name="step"/> (no-op for step &lt;= 0).</summary>
    public static float SnapValue(float value, float step)
        => step <= 0f ? value : MathF.Round(value / step) * step;

    /// <summary>
    /// World-space gizmo axes for an object. World space uses the global axes; local
    /// space uses the object's rotation (normalised rows of the world matrix). The
    /// scale gizmo always works in local axes.
    /// </summary>
    public static Vector3D<float>[] GetAxes(Matrix4X4<float> worldMatrix, GizmoSpace space, GizmoMode mode)
    {
        if (space == GizmoSpace.World && mode != GizmoMode.Scale)
            return new[] { Vector3D<float>.UnitX, Vector3D<float>.UnitY, Vector3D<float>.UnitZ };

        return new[]
        {
            Normalize(new Vector3D<float>(worldMatrix.M11, worldMatrix.M12, worldMatrix.M13), Vector3D<float>.UnitX),
            Normalize(new Vector3D<float>(worldMatrix.M21, worldMatrix.M22, worldMatrix.M23), Vector3D<float>.UnitY),
            Normalize(new Vector3D<float>(worldMatrix.M31, worldMatrix.M32, worldMatrix.M33), Vector3D<float>.UnitZ)
        };
    }

    /// <summary>Rotation-only part of a world matrix (rows normalised so scale is removed).</summary>
    public static Matrix4X4<float> GetRotationMatrix(Matrix4X4<float> worldMatrix)
    {
        var axes = GetAxes(worldMatrix, GizmoSpace.Local, GizmoMode.Translate);
        var x = axes[0];
        var y = axes[1];
        var z = axes[2];
        return new Matrix4X4<float>(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            0f, 0f, 0f, 1f);
    }

    /// <summary>Length in pixels of the pointer delta projected onto a screen-space axis direction.</summary>
    public static float ProjectDeltaOnAxis(Vector2D<float> deltaPx, Vector2D<float> axisScreen)
    {
        float len = MathF.Sqrt(axisScreen.X * axisScreen.X + axisScreen.Y * axisScreen.Y);
        if (len < 1e-4f) return 0f;
        return (deltaPx.X * axisScreen.X + deltaPx.Y * axisScreen.Y) / len;
    }

    /// <summary>
    /// Solve deltaPx = uScreen * u + vScreen * v for the plane handle coefficients.
    /// Returns false when the plane is edge-on (degenerate screen projection).
    /// </summary>
    public static bool TrySolvePlane(Vector2D<float> deltaPx, Vector2D<float> uScreen, Vector2D<float> vScreen, out float u, out float v)
    {
        float det = uScreen.X * vScreen.Y - uScreen.Y * vScreen.X;
        if (MathF.Abs(det) < 1e-3f)
        {
            u = 0f;
            v = 0f;
            return false;
        }

        u = (deltaPx.X * vScreen.Y - deltaPx.Y * vScreen.X) / det;
        v = (uScreen.X * deltaPx.Y - uScreen.Y * deltaPx.X) / det;
        return true;
    }

    /// <summary>Rotation delta in radians for the rotate gizmo, optionally snapped to 15° steps.</summary>
    public static float RotationDelta(float startAngleRad, float currentAngleRad, float sign, bool snap)
    {
        float delta = (currentAngleRad - startAngleRad) * sign;
        if (!snap) return delta;
        float step = RotateSnapDegrees * MathF.PI / 180f;
        return SnapValue(delta, step);
    }

    /// <summary>New local scale after dragging one axis handle by <paramref name="factor"/>.</summary>
    public static Vector3D<float> ScaleAxis(Vector3D<float> startScale, int axis, float factor, bool snap)
    {
        factor = Math.Clamp(factor, MinScaleFactor, MaxScaleFactor);
        float startComponent = axis == 0 ? startScale.X : axis == 1 ? startScale.Y : startScale.Z;
        float component = startComponent * factor;
        if (snap)
        {
            // Snap the resulting component to 0.1 increments, never collapsing it to zero.
            component = MathF.Max(ScaleSnap, SnapValue(component, ScaleSnap));
        }

        return axis switch
        {
            0 => new Vector3D<float>(component, startScale.Y, startScale.Z),
            1 => new Vector3D<float>(startScale.X, component, startScale.Z),
            _ => new Vector3D<float>(startScale.X, startScale.Y, component)
        };
    }

    /// <summary>
    /// New local rotation for the rotate gizmo. World space rotates around the world axis
    /// (converted through the parent when parented); local space rotates around the
    /// object's own axis.
    /// </summary>
    public static Quaternion<float> ComputeLocalRotation(
        Quaternion<float> startLocal,
        int axis,
        Vector3D<float> worldAxis,
        float delta,
        GizmoSpace space,
        Quaternion<float>? parentRotationInverse)
    {
        if (space == GizmoSpace.Local)
        {
            // Rotating about the object's own axis: Silk quaternion multiplication
            // applies the right operand first, so right-multiply by the local rotation.
            var localAxis = axis == 0 ? Vector3D<float>.UnitX : axis == 1 ? Vector3D<float>.UnitY : Vector3D<float>.UnitZ;
            return startLocal * Quaternion<float>.CreateFromAxisAngle(localAxis, delta);
        }

        // World-space rotation is applied after the object's current world orientation.
        var qDelta = Quaternion<float>.CreateFromAxisAngle(worldAxis, delta);
        if (parentRotationInverse is { } parentInv)
            return parentInv * qDelta * Invert(parentInv) * startLocal;
        return qDelta * startLocal;
    }

    /// <summary>Conjugate (inverse) of a unit quaternion.</summary>
    public static Quaternion<float> Invert(Quaternion<float> q) => new(-q.X, -q.Y, -q.Z, q.W);

    /// <summary>Unsigned area of a screen-space polygon in square pixels.</summary>
    public static float PolygonArea(IReadOnlyList<Vector2D<float>> polygon)
    {
        float sum = 0f;
        int count = polygon.Count;
        for (int i = 0; i < count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % count];
            sum += a.X * b.Y - b.X * a.Y;
        }
        return MathF.Abs(sum) * 0.5f;
    }

    /// <summary>Ray-casting point-in-polygon test for a screen-space quad.</summary>
    public static bool PointInPolygon(Vector2D<float> point, IReadOnlyList<Vector2D<float>> polygon)
    {
        bool inside = false;
        int count = polygon.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            bool crosses = (a.Y > point.Y) != (b.Y > point.Y);
            if (crosses)
            {
                float x = (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X;
                if (point.X < x)
                    inside = !inside;
            }
        }
        return inside;
    }

    /// <summary>Shortest distance from a point to the polygon outline in pixels.</summary>
    public static float DistanceToPolygon(Vector2D<float> point, IReadOnlyList<Vector2D<float>> polygon)
    {
        float best = float.MaxValue;
        int count = polygon.Count;
        for (int i = 0; i < count; i++)
        {
            float d = DistanceToSegment(point, polygon[i], polygon[(i + 1) % count]);
            if (d < best) best = d;
        }
        return best;
    }

    public static float DistanceToSegment(Vector2D<float> p, Vector2D<float> a, Vector2D<float> b)
    {
        float abx = b.X - a.X, aby = b.Y - a.Y;
        float len2 = abx * abx + aby * aby;
        if (len2 < 1e-6f) return MathF.Sqrt((p.X - a.X) * (p.X - a.X) + (p.Y - a.Y) * (p.Y - a.Y));
        float t = ((p.X - a.X) * abx + (p.Y - a.Y) * aby) / len2;
        t = Math.Clamp(t, 0f, 1f);
        float cx = a.X + abx * t, cy = a.Y + aby * t;
        return MathF.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy));
    }

    private static Vector3D<float> Normalize(Vector3D<float> v, Vector3D<float> fallback)
    {
        float len = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return len < 1e-6f ? fallback : v * (1f / len);
    }
}
