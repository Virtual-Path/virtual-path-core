using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class SceneStatisticsTests
{
    private static readonly Dictionary<string, string> EnglishLabels = new()
    {
        ["StatsIdle"] = "Idle",
        ["StatsDraws"] = "Draws",
        ["StatsObjects"] = "Objects",
        ["StatsTris"] = "Tris",
        ["StatsVerts"] = "Verts"
    };

    private static string Loc(string key) => EnglishLabels[key];

    [Fact]
    public void Compute_EmptyScene_ReturnsZeros()
    {
        var stats = SceneStatistics.Compute(Array.Empty<SceneObjectViewModel>());
        Assert.Equal(new SceneStats(0, 0, 0, 0), stats);
    }

    [Fact]
    public void Compute_CountsActiveMeshesRecursivelyAndSkipsHiddenAndLights()
    {
        var scene = new SceneService();
        var root = scene.AddCube("Root");
        var sphere = scene.AddSphere("Sphere");
        var child = scene.AddCube("Child");
        Assert.True(scene.ReparentObject(child, root));
        var hidden = scene.AddCube("Hidden");
        hidden.IsVisible = false;
        var light = scene.AddExisting(new SceneObjectViewModel(new SceneObject { Name = "Light" }));

        int expectedTriangles = 0, expectedVertices = 0;
        foreach (var vm in new[] { root, sphere, child })
        {
            var mesh = vm.SceneObject.MeshBlueprint!;
            expectedTriangles += mesh.Indices.Length / 3;
            expectedVertices += mesh.Vertices.Length;
        }

        var stats = SceneStatistics.Compute(scene.SceneObjects);

        Assert.Equal(5, stats.TotalObjects);
        Assert.Equal(3, stats.VisibleObjects);
        Assert.Equal(expectedTriangles, stats.Triangles);
        Assert.Equal(expectedVertices, stats.Vertices);
        Assert.NotNull(light);
        Assert.NotNull(hidden);
    }

    [Fact]
    public void Format_IncludesFpsFrameTimeAndSceneCounts()
    {
        string text = RenderStatsFormatter.Format(60, 7, new SceneStats(3, 5, 12345, 6789), Loc);
        var lines = text.Split('\n');

        Assert.Equal(3, lines.Length);
        Assert.Equal("60 FPS · 16.7 ms", lines[0]);
        Assert.Equal("Draws 7 · Objects 3/5", lines[1]);
        Assert.Equal("Tris 12,345 · Verts 6,789", lines[2]);
    }

    [Fact]
    public void Format_ShowsIdleWhenNoFramesRendered()
    {
        string text = RenderStatsFormatter.Format(0, 0, new SceneStats(0, 0, 0, 0), Loc);
        Assert.StartsWith("Idle\n", text);
    }
}
