using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;

namespace VirtualPathCore.Services;

/// <summary>
/// Pure CPU helpers for the directional shadow pass: scene bounds and the light
/// view-projection matrix. Kept separate from the renderer so the fit can be
/// unit-tested without an OpenGL context.
/// </summary>
public static class ShadowMapMath
{
    /// <summary>Light travel direction used when the scene has no directional light.</summary>
    public static readonly Vector3D<float> DefaultDirection = Vector3D.Normalize(new Vector3D<float>(0.62f, -0.50f, -0.60f));

    public static Bounds3? ComputeBounds(IEnumerable<SceneObject> objects)
    {
        if (objects == null) return null;
        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        bool any = false;

        void Walk(SceneObject obj)
        {
            if (obj == null || !obj.Active) return;
            var mesh = obj.MeshBlueprint;
            if (mesh != null && mesh.Vertices.Length > 0)
            {
                var world = obj.Transform.WorldMatrix;
                foreach (var vertex in mesh.Vertices)
                {
                    var p = Vector3D.Transform(vertex.Position, world);
                    min = Vector3D.Min(min, p);
                    max = Vector3D.Max(max, p);
                    any = true;
                }
            }
            foreach (var child in obj.Children)
                Walk(child);
        }

        foreach (var obj in objects)
            Walk(obj);
        return any ? new Bounds3(min, max) : null;
    }

    /// <summary>
    /// Build the row-vector light view-projection matrix (pass straight to the shader as
    /// <c>LightViewProj</c>) that tightly fits <paramref name="bounds"/> around the light.
    /// </summary>
    public static Matrix4X4<float> BuildLightViewProjection(Bounds3 bounds, Vector3D<float> lightDirection,
        out Vector3D<float> lightPosition)
    {
        Vector3D<float> dir = lightDirection;
        float len = dir.Length;
        dir = len > 1e-5f ? dir / len : DefaultDirection;

        var center = (bounds.Min + bounds.Max) * 0.5f;
        float radius = MathF.Max(Vector3D.Distance(bounds.Min, bounds.Max) * 0.5f, 0.5f);
        float halfExtent = radius * 1.18f;

        // The light looks along its travel direction, so position it opposite that direction.
        lightPosition = center - dir * (radius * 2.6f);
        var up = MathF.Abs(dir.Y) > 0.95f ? Vector3D<float>.UnitZ : Vector3D<float>.UnitY;
        var view = Matrix4X4.CreateLookAt(lightPosition, center, up);
        var projection = Matrix4X4.CreateOrthographic(halfExtent * 2f, halfExtent * 2f, 0.05f, radius * 5.6f);
        return view * projection;
    }
}
