using System;
using System.IO;
using System.Linq;
using System.Text;
using VirtualPathCore.Services;
using Xunit;

namespace VirtualPathCore.Tests;

public class IndustrialSceneTests
{
    [Theory]
    [InlineData(IndustrialSceneType.InspectionLine)]
    [InlineData(IndustrialSceneType.BinPicking)]
    [InlineData(IndustrialSceneType.Palletizing)]
    [InlineData(IndustrialSceneType.Assembly)]
    [InlineData(IndustrialSceneType.Measurement)]
    [InlineData(IndustrialSceneType.SurfaceDefect)]
    public void Generator_BuildsEverySceneType(IndustrialSceneType type)
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions
        {
            SceneType = type,
            Seed = 7,
            WorkpieceCount = 6,
            IncludeDefects = true
        });
        Assert.NotNull(scene.SceneObjects);
        Assert.True(scene.SceneObjects.Count >= 5, $"{type} objects={scene.SceneObjects.Count}");
        Assert.Contains(scene.SceneObjects, o => o.Name.Contains(type == IndustrialSceneType.InspectionLine ? "WP_" : ""));
        var preset = IndustrialSceneGenerator.GetCameraPreset(type);
        Assert.True(preset.Distance > 0f);
    }

    [Fact]
    public void DepthSnapshot_LinearizesDepthToMillimetres()
    {
        float[] depth = { 0.5f, 0.999995f, 0f };
        var mm = DepthSnapshot.ToMillimetres(depth, 3, 1, 0.1f, 100f);
        Assert.InRange(mm[0], 198, 202);
        Assert.Equal(0, mm[1]);
        Assert.Equal(0, mm[2]);
    }

    [Fact]
    public void VisionPackage_ExportsAllFiles()
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine, Seed = 3, WorkpieceCount = 4 });
        var snapshots = scene.SceneObjects.Select(VisionDatasetExporter.Snapshot).ToList();
        Assert.NotEmpty(snapshots);

        float[] depth = { 0.5f, 0.5f, 0.5f, 0.999995f };
        byte[] rgba = new byte[16];
        for (int i = 0; i < 4; i++) { rgba[i * 4] = 200; rgba[i * 4 + 1] = 100; rgba[i * 4 + 2] = 50; rgba[i * 4 + 3] = 255; }
        string json = DepthSnapshot.BuildIntrinsicsJson(2, 2, 45f,
            new Silk.NET.Maths.Vector3D<float>(0, 0, 1), new Silk.NET.Maths.Vector3D<float>(0, 0, 1),
            new Silk.NET.Maths.Vector3D<float>(1, 0, 0), new Silk.NET.Maths.Vector3D<float>(0, 1, 0), 0.1f, 100f);
        var capture = new CameraCapture(2, 2, depth, 0.1f, 100f, json, rgba);

        string dir = Path.Combine(Path.GetTempPath(), "vp-ind-" + Guid.NewGuid().ToString("N"));
        try
        {
            var files = VisionDatasetExporter.ExportPackage(dir, capture, snapshots, "InspectionLine", 3, 4, true);
            Assert.True(File.Exists(Path.Combine(dir, "depth.png")));
            Assert.True(File.Exists(Path.Combine(dir, "rgb.png")));
            Assert.True(File.Exists(Path.Combine(dir, "intrinsics.json")));
            Assert.True(File.Exists(Path.Combine(dir, "instances.json")));
            Assert.True(File.Exists(Path.Combine(dir, "manifest.json")));
            Assert.True(File.Exists(Path.Combine(dir, "pointcloud.ply")));
            var png = File.ReadAllBytes(Path.Combine(dir, "depth.png"));
            Assert.Equal(137, png[0]);
            var manifest = File.ReadAllText(Path.Combine(dir, "manifest.json"), Encoding.UTF8);
            Assert.Contains("InspectionLine", manifest);
            Assert.Contains("instances", manifest);
            var ply = File.ReadAllText(Path.Combine(dir, "pointcloud.ply"), Encoding.ASCII);
            Assert.Contains("element vertex 3", ply);
            Assert.True(files.Count >= 6);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
