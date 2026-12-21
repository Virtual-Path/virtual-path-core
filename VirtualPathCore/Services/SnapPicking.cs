using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public enum SnapKind
{
    Surface,
    Vertex,
    EdgeMidpoint,
    FaceCenter,
    Ground
}

/// <summary>Result of a measurement-curious pick: the snapped world point and what it hit.</summary>
public readonly record struct SnapPick(Vector3D<float> Point, SnapKind Kind, SceneObjectViewModel? Object, float Distance);

/// <summary>
/// Measurement snapping: ray-picks the scene, then snaps to the nearest vertex, edge
/// midpoint or face centre of the hit object within a pixel radius (only features that
/// are not hidden behind the surface hit). Falls back to the surface hit point, and to
/// the ground plane (Y = 0) when the ray misses the scene.
/// </summary>
public static class SnapPicking
{
    public static SnapPick? Pick(SceneService sceneService, Camera camera, float viewportWidth, float viewportHeight,
        float x, float y, float snapRadiusPixels = 12f)
    {
        if (camera == null || viewportWidth <= 0 || viewportHeight <= 0)
            return null;

        var (origin, dir) = PickingService.GetRay(camera, viewportWidth, viewportHeight, x, y);
        var hit = PickingService.PickWithPoint(sceneService.SceneObjects, origin, dir);

        if (hit != null)
        {
            var (vm, hitDistance, hitPoint) = hit.Value;
            var snapped = TrySnapToFeatures(vm, camera, viewportWidth, viewportHeight, origin, dir, hitDistance, x, y, snapRadiusPixels);
            if (snapped != null)
                return snapped;
            return new SnapPick(hitPoint, SnapKind.Surface, vm, hitDistance);
        }

        // Ground plane intersection (Y = 0) for floor-referenced measurements.
        if (MathF.Abs(dir.Y) > 1e-6f)
        {
            float t = -origin.Y / dir.Y;
            if (t > 1e-4f)
                return new SnapPick(origin + dir * t, SnapKind.Ground, null, t);
        }

        return null;
    }

    private static SnapPick? TrySnapToFeatures(SceneObjectViewModel vm, Camera camera, float viewportWidth, float viewportHeight,
        Vector3D<float> origin, Vector3D<float> dir, float hitDistance, float x, float y, float snapRadiusPixels)
    {
        var obj = vm.SceneObject;
        var mesh = obj.MeshBlueprint;
        if (mesh == null || mesh.Vertices.Length == 0 || mesh.Indices.Length < 3)
            return null;
        if (mesh.Vertices.Length > 60000)
            return null;

        var world = obj.Transform.WorldMatrix;
        var pointer = new Vector2D<float>(x, y);
        float bestScore = float.MaxValue;
        SnapPick? best = null;
        int triangleCount = mesh.Indices.Length / 3;
        bool includeEdges = triangleCount <= 12000;
        bool includeFaces = triangleCount <= 6000;

        // A feature within the snap radius sits slightly off the click ray; account for
        // the extra ray depth that lateral offset adds before rejecting features hidden
        // behind the visible surface (e.g. the back corner of a cube).
        float worldPerPixel = 2f * hitDistance * MathF.Tan(camera.Fov * MathF.PI / 360f) / viewportHeight;
        float depthTolerance = snapRadiusPixels * worldPerPixel + 0.01f;

        void Consider(Vector3D<float> localPoint, SnapKind kind, float kindPenalty)
        {
            var worldPoint = Vector3D.Transform(localPoint, world);
            float depth = Vector3D.Dot(worldPoint - origin, dir);
            // Features further along the ray than the visible surface are hidden.
            if (depth > hitDistance + depthTolerance)
                return;
            var projected = PickingService.Project(worldPoint, camera, viewportWidth, viewportHeight);
            if (projected == null)
                return;
            float dx = projected.Value.X - pointer.X;
            float dy = projected.Value.Y - pointer.Y;
            float screenDistance = MathF.Sqrt(dx * dx + dy * dy);
            if (screenDistance > snapRadiusPixels)
                return;
            // Prefer closer screen matches; tiny penalty ranks vertex > midpoint > face centre.
            float score = screenDistance + kindPenalty + MathF.Max(0f, hitDistance - depth) * 0.01f;
            if (score < bestScore)
            {
                bestScore = score;
                best = new SnapPick(worldPoint, kind, vm, depth);
            }
        }

        // Vertices: MeshBuilder de-duplicates by position+normal, so collapse identical points.
        var seenVertices = new HashSet<(long, long, long)>();
        foreach (var vertex in mesh.Vertices)
        {
            var p = vertex.Position;
            var key = (Quantize(p.X), Quantize(p.Y), Quantize(p.Z));
            if (!seenVertices.Add(key))
                continue;
            Consider(p, SnapKind.Vertex, 0f);
        }

        if (includeEdges)
        {
            var seenEdges = new HashSet<(uint, uint)>();
            var v = mesh.Vertices;
            var idx = mesh.Indices;
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                uint a = idx[i], b = idx[i + 1], c = idx[i + 2];
                ConsiderEdge(seenEdges, v, a, b, Consider);
                ConsiderEdge(seenEdges, v, b, c, Consider);
                ConsiderEdge(seenEdges, v, c, a, Consider);
                if (includeFaces)
                {
                    var centroid = (v[a].Position + v[b].Position + v[c].Position) / 3f;
                    Consider(centroid, SnapKind.FaceCenter, 0.4f);
                }
            }
        }

        return best;
    }

    private static void ConsiderEdge(HashSet<(uint, uint)> seen, Vertex[] vertices, uint a, uint b,
        Action<Vector3D<float>, SnapKind, float> consider)
    {
        if (a == b) return;
        var key = a < b ? (a, b) : (b, a);
        if (!seen.Add(key))
            return;
        // Vertices on a seam are duplicated with different normals; snapping the same
        // midpoint twice would be wasteful but harmless, so we still dedupe by indices.
        consider((vertices[a].Position + vertices[b].Position) * 0.5f, SnapKind.EdgeMidpoint, 0.2f);
    }

    private static long Quantize(float value) => (long)MathF.Round(value * 10000f);
}
