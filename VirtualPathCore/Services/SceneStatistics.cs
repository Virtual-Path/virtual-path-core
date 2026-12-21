using System;
using System.Collections.Generic;
using System.Globalization;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>CPU-side scene statistics for the render stats overlay (active meshes only).</summary>
public readonly record struct SceneStats(int VisibleObjects, int TotalObjects, int Triangles, int Vertices);

public static class SceneStatistics
{
    /// <summary>Walk the scene hierarchy and count active meshes, triangles and vertices.</summary>
    public static SceneStats Compute(IEnumerable<SceneObjectViewModel> roots)
    {
        int visible = 0, total = 0, triangles = 0, vertices = 0;
        foreach (var root in roots)
            Walk(root, ref visible, ref total, ref triangles, ref vertices);
        return new SceneStats(visible, total, triangles, vertices);
    }

    private static void Walk(SceneObjectViewModel vm, ref int visible, ref int total, ref int triangles, ref int vertices)
    {
        total++;
        if (vm.IsVisible)
        {
            var mesh = vm.SceneObject.MeshBlueprint;
            if (mesh != null)
            {
                visible++;
                triangles += mesh.Indices.Length / 3;
                vertices += mesh.Vertices.Length;
            }
        }

        foreach (var child in vm.Children)
            Walk(child, ref visible, ref total, ref triangles, ref vertices);
    }
}

/// <summary>Formats the viewport stats overlay text (FPS, draw calls, scene counts).</summary>
public static class RenderStatsFormatter
{
    public static string Format(double fps, int drawCalls, SceneStats stats, Func<string, string> loc)
    {
        string line1 = fps > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{fps:0} FPS · {1000.0 / fps:0.0} ms")
            : loc("StatsIdle");
        string line2 = $"{loc("StatsDraws")} {drawCalls} · {loc("StatsObjects")} {stats.VisibleObjects}/{stats.TotalObjects}";
        string line3 = string.Create(CultureInfo.InvariantCulture,
            $"{loc("StatsTris")} {stats.Triangles:N0} · {loc("StatsVerts")} {stats.Vertices:N0}");
        return line1 + "\n" + line2 + "\n" + line3;
    }
}
