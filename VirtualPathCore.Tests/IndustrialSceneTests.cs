using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;
using Xunit;
using Xunit.Abstractions;

namespace VirtualPathCore.Tests;

public class IndustrialSceneTests
{
    private readonly ITestOutputHelper _output;

    public IndustrialSceneTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static IEnumerable<SceneObjectViewModel> Flatten(IEnumerable<SceneObjectViewModel> roots)
    {
        foreach (var vm in roots)
        {
            yield return vm;
            foreach (var child in Flatten(vm.Children))
                yield return child;
        }
    }

    [Theory]
    [InlineData(IndustrialSceneType.InspectionLine)]
    [InlineData(IndustrialSceneType.BinPicking)]
    [InlineData(IndustrialSceneType.Palletizing)]
    [InlineData(IndustrialSceneType.Assembly)]
    [InlineData(IndustrialSceneType.Measurement)]
    [InlineData(IndustrialSceneType.SurfaceDefect)]
    public void Generator_ProducesDetailedValidGeometry(IndustrialSceneType type)
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions
        {
            SceneType = type,
            Seed = 42,
            WorkpieceCount = 8,
            IncludeDefects = true
        });

        var all = Flatten(scene.SceneObjects).ToList();
        int triangles = 0, vertices = 0;
        foreach (var vm in all)
        {
            var mesh = vm.SceneObject.MeshBlueprint;
            Assert.NotNull(mesh);
            Assert.NotNull(vm.SceneObject.Material);
            var v = mesh!.Vertices;
            var idx = mesh.Indices;
            Assert.True(v.Length > 0, $"{type}/{vm.Name} has no vertices");
            Assert.True(idx.Length > 0 && idx.Length % 3 == 0, $"{type}/{vm.Name} has invalid index count {idx.Length}");
            foreach (uint i in idx)
                Assert.True(i < (uint)v.Length, $"{type}/{vm.Name} index {i} out of range {v.Length}");
            foreach (var vert in v)
            {
                Assert.True(float.IsFinite(vert.Position.X) && float.IsFinite(vert.Position.Y) && float.IsFinite(vert.Position.Z));
                Assert.True(float.IsFinite(vert.Normal.X) && float.IsFinite(vert.Normal.Y) && float.IsFinite(vert.Normal.Z));
                float len = MathF.Sqrt(vert.Normal.X * vert.Normal.X + vert.Normal.Y * vert.Normal.Y + vert.Normal.Z * vert.Normal.Z);
                Assert.InRange(len, 0.98f, 1.02f);
            }
            triangles += idx.Length / 3;
            vertices += v.Length;
        }

        _output.WriteLine($"{type}: roots={scene.SceneObjects.Count} objects={all.Count} triangles={triangles} vertices={vertices}");
        Assert.True(all.Count >= 20, $"{type} has only {all.Count} objects");
        Assert.True(triangles >= 3500, $"{type} has only {triangles} triangles");
        Assert.True(triangles <= 250000, $"{type} has too many triangles: {triangles}");
    }

    [Theory]
    [InlineData(IndustrialSceneType.InspectionLine, new[] { "Factory_Floor", "Factory_Wall", "Conveyor_Frame", "Conveyor_Belt", "Conveyor_Drive", "Gantry_Frame", "Inspection_Camera", "Robot_Arm", "Robot_Tool", "Control_Cabinet", "Stack_Light", "Safety_Fence_BackLeft", "Bin_OK", "Bin_NG" })]
    [InlineData(IndustrialSceneType.BinPicking, new[] { "Bin_Main", "Bin_Main_Rim", "Robot_Arm", "Robot_Tool", "Part_Defect_MissingHole" })]
    [InlineData(IndustrialSceneType.Palletizing, new[] { "Pallet_Base", "Infeed_Conveyor_Frame", "Infeed_Conveyor_Rollers", "Carton_00_Layer0", "Carton_00_Layer0_Tape", "Carton_00_Layer0_Label", "Carton_Defect_Tilted", "Robot_Arm", "Control_Cabinet", "Safety_Fence_A" })]
    [InlineData(IndustrialSceneType.Assembly, new[] { "Fixture_Base", "Fixture_Plate", "Fixture_MountingHoles", "Assembly_Pin_0", "Assembly_Plate", "Assembly_Plate_Cutouts", "Assembly_Bracket", "Assembly_Boss", "Assembly_Clamp_0", "Assembly_Clamp_0_Handle", "Assembly_Defect_Spacer", "Assembly_SpareBushings" })]
    [InlineData(IndustrialSceneType.Measurement, new[] { "Granite_Stand", "Granite_Plate", "Granite_InsertThreads", "Gauge_StepA", "Gauge_StepB", "Gauge_StepC", "Gauge_Pin", "Gauge_Boss", "Gauge_VBlock", "Gauge_SlotBlock", "Gauge_Slot", "Gauge_DialIndicator", "Gauge_DialFace", "Gauge_DialNeedle", "Gauge_Defect_Bump" })]
    [InlineData(IndustrialSceneType.SurfaceDefect, new[] { "Machine_Table", "Test_Plate", "Test_Plate_Holes", "Table_Clamp_0", "Surface_Scratch_1", "Surface_Scratch_2", "Surface_Pit_1", "Surface_Stain_1", "Surface_Scratch_Defect", "Inspection_Gantry", "Inspection_LightBar_Housing", "Inspection_LightBar_Emitter" })]
    public void Generator_SceneContainsExpectedParts(IndustrialSceneType type, string[] expectedNames)
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = type, Seed = 42, WorkpieceCount = 8, IncludeDefects = true });
        var names = Flatten(scene.SceneObjects).Select(o => o.Name).ToHashSet();
        foreach (var expected in expectedNames)
            Assert.Contains(expected, names);
    }

    [Fact]
    public void Generator_CustomMeshesSurviveProjectRoundTrip()
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine, Seed = 5, WorkpieceCount = 6, IncludeDefects = true });
        int roots = scene.SceneObjects.Count;
        int triangles = Flatten(scene.SceneObjects).Sum(o => o.SceneObject.MeshBlueprint!.Indices.Length / 3);

        string path = Path.Combine(Path.GetTempPath(), "vp-ind-" + Guid.NewGuid().ToString("N") + ".vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects.ToList(), scene.Animation);
            var loaded = ProjectService.LoadWithKeyframes(path);
            int loadedTriangles = Flatten(loaded.Roots).Sum(o => o.SceneObject.MeshBlueprint!.Indices.Length / 3);
            Assert.Equal(roots, loaded.Roots.Count);
            Assert.Equal(triangles, loadedTriangles);
            Assert.Contains(loaded.Roots, r => r.Name == "Conveyor_Frame");
            Assert.Contains(loaded.Roots, r => r.Name == "Robot_Arm");
        }
        finally
        {
            try { File.Delete(path); } catch { }
        }
    }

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
