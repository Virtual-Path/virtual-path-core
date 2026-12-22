using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>One object pair reported by <see cref="InterferenceChecker"/>.</summary>
public readonly record struct InterferencePair(
    string NameA, string NameB, bool Intersects, float Gap, Vector3D<float> Overlap, float Depth);

public sealed class InterferenceReport
{
    public List<InterferencePair> Pairs { get; } = new();
    public int IntersectingCount { get; set; }
    public int NearCount { get; set; }
}

/// <summary>
/// World-space axis-aligned bounding-box interference and clearance check. Pure CPU code so it
/// is unit-testable; lights and empty group objects are ignored and child meshes are checked
/// individually.
/// </summary>
public static class InterferenceChecker
{
    private const float Epsilon = 1e-5f;

    public static List<(string Name, Bounds3 Bounds)> CollectMeshBounds(IEnumerable<SceneObjectViewModel> roots)
    {
        var result = new List<(string Name, Bounds3 Bounds)>();
        if (roots == null) return result;
        void Walk(SceneObjectViewModel vm)
        {
            var obj = vm.SceneObject;
            var mesh = obj.MeshBlueprint;
            if (obj.Active && mesh != null && mesh.Vertices.Length > 0)
            {
                var world = obj.Transform.WorldMatrix;
                var min = new Vector3D<float>(float.MaxValue);
                var max = new Vector3D<float>(float.MinValue);
                foreach (var vertex in mesh.Vertices)
                {
                    var p = Vector3D.Transform(vertex.Position, world);
                    min = Vector3D.Min(min, p);
                    max = Vector3D.Max(max, p);
                }
                result.Add((vm.Name, new Bounds3(min, max)));
            }
            foreach (var child in vm.Children)
                Walk(child);
        }
        foreach (var root in roots)
            Walk(root);
        return result;
    }

    public static InterferenceReport Check(IEnumerable<SceneObjectViewModel> roots, float clearanceThreshold, int maxResults = 60)
    {
        var report = new InterferenceReport();
        var items = CollectMeshBounds(roots);
        float threshold = MathF.Max(0f, clearanceThreshold);

        for (int i = 0; i < items.Count; i++)
        {
            for (int j = i + 1; j < items.Count; j++)
            {
                var a = items[i].Bounds;
                var b = items[j].Bounds;
                float ox = MathF.Min(a.Max.X, b.Max.X) - MathF.Max(a.Min.X, b.Min.X);
                float oy = MathF.Min(a.Max.Y, b.Max.Y) - MathF.Max(a.Min.Y, b.Min.Y);
                float oz = MathF.Min(a.Max.Z, b.Max.Z) - MathF.Max(a.Min.Z, b.Min.Z);
                if (ox > Epsilon && oy > Epsilon && oz > Epsilon)
                {
                    float depth = MathF.Min(ox, MathF.Min(oy, oz));
                    report.IntersectingCount++;
                    report.Pairs.Add(new InterferencePair(items[i].Name, items[j].Name, true, 0f, new Vector3D<float>(ox, oy, oz), depth));
                    continue;
                }
                float gx = MathF.Max(0f, -ox);
                float gy = MathF.Max(0f, -oy);
                float gz = MathF.Max(0f, -oz);
                float gap = MathF.Sqrt(gx * gx + gy * gy + gz * gz);
                if (gap <= threshold + Epsilon)
                {
                    report.NearCount++;
                    report.Pairs.Add(new InterferencePair(items[i].Name, items[j].Name, false, gap, Vector3D<float>.Zero, 0f));
                }
            }
        }

        report.Pairs.Sort((p, q) =>
        {
            if (p.Intersects != q.Intersects) return p.Intersects ? -1 : 1;
            if (p.Intersects) return q.Depth.CompareTo(p.Depth);
            return p.Gap.CompareTo(q.Gap);
        });
        if (maxResults > 0 && report.Pairs.Count > maxResults)
            report.Pairs.RemoveRange(maxResults, report.Pairs.Count - maxResults);
        return report;
    }
}
