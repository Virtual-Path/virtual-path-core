using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public readonly record struct PickResult(SceneObjectViewModel Object, float Distance);

/// <summary>CPU ray-triangle picking and projection helpers for the editor viewport.</summary>
public static class PickingService
{
    /// <summary>Build the world-space pick ray for a viewport pixel.</summary>
    public static (Vector3D<float> Origin, Vector3D<float> Direction) GetRay(Camera camera,
        float viewportWidth, float viewportHeight, float x, float y)
    {
        float ndcX = 2f * x / viewportWidth - 1f;
        float ndcY = 1f - 2f * y / viewportHeight;
        float aspect = viewportWidth / viewportHeight;
        float tanHalf = MathF.Tan(camera.Fov * MathF.PI / 360f);
        var dir = camera.Front + camera.Right * (ndcX * aspect * tanHalf) + camera.Up * (ndcY * tanHalf);
        return (camera.Position, Vector3D.Normalize(dir));
    }

    public static PickResult? Pick(SceneService sceneService, Camera camera, float viewportWidth, float viewportHeight, float x, float y)
        => Pick(sceneService.SceneObjects, camera, viewportWidth, viewportHeight, x, y);

    public static PickResult? Pick(IEnumerable<SceneObjectViewModel> roots, Camera camera,
        float viewportWidth, float viewportHeight, float x, float y)
    {
        if (camera == null || viewportWidth <= 0 || viewportHeight <= 0)
            return null;

        var (origin, dir) = GetRay(camera, viewportWidth, viewportHeight, x, y);
        var best = PickWithPoint(roots, origin, dir);
        return best == null ? null : new PickResult(best.Value.Object, best.Value.Distance);
    }

    /// <summary>Closest ray/triangle hit including the world-space intersection point.</summary>
    public static (SceneObjectViewModel Object, float Distance, Vector3D<float> Point)? PickWithPoint(
        IEnumerable<SceneObjectViewModel> roots, Vector3D<float> origin, Vector3D<float> dir)
    {
        Hit? best = null;
        Walk(roots, origin, dir, ref best);
        return best == null ? null : (best.Value.Object, best.Value.Distance, best.Value.Point);
    }

    private readonly record struct Hit(SceneObjectViewModel Object, float Distance, Vector3D<float> Point);

    private static void Walk(IEnumerable<SceneObjectViewModel> list, Vector3D<float> origin, Vector3D<float> dir, ref Hit? best)
    {
        foreach (var vm in list)
        {
            var obj = vm.SceneObject;
            var mesh = obj.MeshBlueprint;
            if (obj.Active && mesh != null && mesh.Vertices.Length > 0)
            {
                var world = obj.Transform.WorldMatrix;
                var inv = world.Invert();
                var localOrigin = Vector3D.Transform(origin, inv);
                var localEnd = Vector3D.Transform(origin + dir, inv);
                var localDir = localEnd - localOrigin;

                if (RayHitsBounds(mesh.Vertices, localOrigin, localDir))
                    TestTriangles(vm, mesh, localOrigin, localDir, origin, dir, ref best);
            }

            if (vm.Children.Count > 0)
                Walk(vm.Children, origin, dir, ref best);
        }
    }

    private static bool RayHitsBounds(Vertex[] vertices, Vector3D<float> origin, Vector3D<float> dir)
    {
        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        for (int i = 0; i < vertices.Length; i++)
        {
            var p = vertices[i].Position;
            min.X = MathF.Min(min.X, p.X); min.Y = MathF.Min(min.Y, p.Y); min.Z = MathF.Min(min.Z, p.Z);
            max.X = MathF.Max(max.X, p.X); max.Y = MathF.Max(max.Y, p.Y); max.Z = MathF.Max(max.Z, p.Z);
        }
        float tmin = 0f, tmax = float.MaxValue;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = axis == 0 ? origin.X : axis == 1 ? origin.Y : origin.Z;
            float d = axis == 0 ? dir.X : axis == 1 ? dir.Y : dir.Z;
            float mn = axis == 0 ? min.X : axis == 1 ? min.Y : min.Z;
            float mx = axis == 0 ? max.X : axis == 1 ? max.Y : max.Z;
            if (MathF.Abs(d) < 1e-8f)
            {
                if (o < mn || o > mx) return false;
                continue;
            }
            float inv = 1f / d;
            float t1 = (mn - o) * inv;
            float t2 = (mx - o) * inv;
            if (t1 > t2) (t1, t2) = (t2, t1);
            tmin = MathF.Max(tmin, t1);
            tmax = MathF.Min(tmax, t2);
            if (tmin > tmax) return false;
        }
        return true;
    }

    private static void TestTriangles(SceneObjectViewModel vm, MeshData mesh, Vector3D<float> origin, Vector3D<float> dir,
        Vector3D<float> worldOrigin, Vector3D<float> worldDir, ref Hit? best)
    {
        var v = mesh.Vertices;
        var idx = mesh.Indices;
        for (int i = 0; i + 2 < idx.Length; i += 3)
        {
            var a = v[idx[i]].Position;
            var b = v[idx[i + 1]].Position;
            var c = v[idx[i + 2]].Position;

            var edge1 = b - a;
            var edge2 = c - a;
            var pvec = Vector3D.Cross(dir, edge2);
            float det = Vector3D.Dot(edge1, pvec);
            if (MathF.Abs(det) < 1e-9f) continue;
            float invDet = 1f / det;

            var tvec = origin - a;
            float u = Vector3D.Dot(tvec, pvec) * invDet;
            if (u < 0f || u > 1f) continue;

            var qvec = Vector3D.Cross(tvec, edge1);
            float vv = Vector3D.Dot(dir, qvec) * invDet;
            if (vv < 0f || u + vv > 1f) continue;

            float t = Vector3D.Dot(edge2, qvec) * invDet;
            if (t <= 1e-4f) continue;
            if (best == null || t < best.Value.Distance)
            {
                // localDir = Transform(origin + dir, inv) - Transform(origin, inv), so the
                // ray parameter t is shared by both spaces (the affine map preserves it)
                // and the world hit point is simply origin + dir * t.
                best = new Hit(vm, t, worldOrigin + worldDir * t);
            }
        }
    }

    /// <summary>World-space axis-aligned bounds of an object and its visible children, or null if it has no geometry.</summary>
    public static Bounds3? GetWorldBounds(SceneObjectViewModel root)
    {
        if (root == null) return null;
        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        bool any = false;
        CollectBounds(root, ref min, ref max, ref any);
        return any ? new Bounds3(min, max) : null;
    }

    /// <summary>World-space bounds of an object and its children (used for selection outlines).</summary>
    public static bool TryGetWorldBounds(SceneObjectViewModel root, out Vector3D<float> min, out Vector3D<float> max)
    {
        min = new Vector3D<float>(float.MaxValue);
        max = new Vector3D<float>(float.MinValue);
        bool any = false;
        CollectBounds(root, ref min, ref max, ref any);
        return any;
    }

    private static void CollectBounds(SceneObjectViewModel vm, ref Vector3D<float> min, ref Vector3D<float> max, ref bool any)
    {
        var obj = vm.SceneObject;
        var mesh = obj.MeshBlueprint;
        if (obj.Active && mesh != null && mesh.Vertices.Length > 0)
        {
            var world = obj.Transform.WorldMatrix;
            foreach (var vertex in mesh.Vertices)
            {
                var p = Vector3D.Transform(vertex.Position, world);
                min.X = MathF.Min(min.X, p.X); min.Y = MathF.Min(min.Y, p.Y); min.Z = MathF.Min(min.Z, p.Z);
                max.X = MathF.Max(max.X, p.X); max.Y = MathF.Max(max.Y, p.Y); max.Z = MathF.Max(max.Z, p.Z);
                any = true;
            }
        }
        foreach (var child in vm.Children)
            CollectBounds(child, ref min, ref max, ref any);
    }

    /// <summary>Project a world-space point to viewport pixels. Returns null when behind the camera.</summary>
    public static Vector2D<float>? Project(Vector3D<float> world, Camera camera, float viewportWidth, float viewportHeight)
    {
        if (camera == null || viewportWidth <= 0 || viewportHeight <= 0) return null;
        var vp = camera.View * camera.Projection;
        float x = world.X * vp.M11 + world.Y * vp.M21 + world.Z * vp.M31 + vp.M41;
        float y = world.X * vp.M12 + world.Y * vp.M22 + world.Z * vp.M32 + vp.M42;
        float w = world.X * vp.M14 + world.Y * vp.M24 + world.Z * vp.M34 + vp.M44;
        if (w <= 1e-5f) return null;
        float ndcX = x / w;
        float ndcY = y / w;
        return new Vector2D<float>((ndcX + 1f) * 0.5f * viewportWidth, (1f - ndcY) * 0.5f * viewportHeight);
    }
}
