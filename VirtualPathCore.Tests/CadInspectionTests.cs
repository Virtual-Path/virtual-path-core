using System;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class CadInspectionTests
{
    public CadInspectionTests()
    {
        UnitService.SetUnit(UnitService.Millimeters);
    }

    // ---------- Section plane ----------

    [Theory]
    [InlineData(0, false, 0.5f)]
    [InlineData(1, false, 0.5f)]
    [InlineData(2, false, -0.25f)]
    [InlineData(0, true, 0.5f)]
    [InlineData(1, true, 0.5f)]
    [InlineData(2, true, -0.25f)]
    public void SectionPlane_ClipVector_MatchesPlane_AndClipsPositiveSide(int axis, bool flip, float offset)
    {
        var state = new SectionPlaneState(true, axis, offset, flip);
        var normal = state.Normal;
        var origin = state.Origin;

        Assert.False(state.IsClipped(origin));
        Assert.True(state.IsClipped(origin + normal));
        Assert.False(state.IsClipped(origin - normal));

        var clip = state.ClipVector;
        Assert.Equal(normal.X, clip.X, 4);
        Assert.Equal(normal.Y, clip.Y, 4);
        Assert.Equal(normal.Z, clip.Z, 4);
        float expectedW = -(origin.X * normal.X + origin.Y * normal.Y + origin.Z * normal.Z);
        Assert.Equal(expectedW, clip.W, 4);

        // Flip swaps the discarded side.
        var flipped = state with { Flip = !flip };
        Assert.True(flipped.IsClipped(origin - normal));
        Assert.False(flipped.IsClipped(origin + normal));
    }

    [Fact]
    public void SectionPlane_Disabled_NeverClips()
    {
        var state = new SectionPlaneState(false, 1, 0f, false);
        Assert.False(state.IsClipped(new Vector3D<float>(0f, 100f, 0f)));
    }

    // ---------- Interference checker ----------

    [Fact]
    public void InterferenceChecker_ReportsOverlaps_SortedByDepth()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        var b = scene.AddCube("B");
        b.PositionX = 0.25f;
        var c = scene.AddCube("C");
        c.PositionX = 0.5f;

        var report = InterferenceChecker.Check(scene.SceneObjects, 0f);

        Assert.Equal(3, report.IntersectingCount);
        Assert.Equal(0, report.NearCount);
        Assert.Equal(3, report.Pairs.Count);
        Assert.All(report.Pairs, p => Assert.True(p.Intersects));
        Assert.Equal(0.75f, report.Pairs[0].Depth, 3);
        Assert.Equal(0.5f, report.Pairs[^1].Depth, 3);
        Assert.True(report.Pairs[0].Depth >= report.Pairs[1].Depth);
        Assert.True(report.Pairs[1].Depth >= report.Pairs[2].Depth);
    }

    [Fact]
    public void InterferenceChecker_ReportsNearContacts_WithinThresholdOnly()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        var b = scene.AddCube("B");
        b.PositionX = 1.03f; // 0.03 m gap between 1 m cubes

        var near = InterferenceChecker.Check(scene.SceneObjects, 0.05f);
        Assert.Equal(0, near.IntersectingCount);
        Assert.Equal(1, near.NearCount);
        var pair = Assert.Single(near.Pairs);
        Assert.False(pair.Intersects);
        Assert.Equal(0.03f, pair.Gap, 3);

        var none = InterferenceChecker.Check(scene.SceneObjects, 0.01f);
        Assert.Empty(none.Pairs);
        Assert.Equal(0, none.NearCount);
    }

    [Fact]
    public void InterferenceChecker_ChecksChildMeshes_AndIgnoresHiddenAndLights()
    {
        var scene = new SceneService();
        var root = scene.AddCube("Root");
        var child = scene.AddCube("Child");
        Assert.True(scene.ReparentObject(child, root));
        child.PositionX = 0.75f;

        var hidden = scene.AddCube("Hidden");
        hidden.PositionX = 0.75f;
        hidden.IsVisible = false;
        scene.AddExisting(new SceneObjectViewModel(new SceneObject { Name = "Light" }));

        var report = InterferenceChecker.Check(scene.SceneObjects, 0f);

        var pair = Assert.Single(report.Pairs);
        Assert.Equal("Root", pair.NameA);
        Assert.Equal("Child", pair.NameB);
        Assert.True(pair.Intersects);
    }

    [Fact]
    public void InterferenceChecker_MaxResults_TrimsListButKeepsTotals()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        var b = scene.AddCube("B");
        b.PositionX = 0.25f;
        var c = scene.AddCube("C");
        c.PositionX = 0.5f;

        var report = InterferenceChecker.Check(scene.SceneObjects, 0f, maxResults: 1);
        Assert.Single(report.Pairs);
        Assert.Equal(3, report.IntersectingCount);
    }

    // ---------- Dimension geometry ----------

    [Fact]
    public void DimensionGeometry_ForBounds_ProducesThreeAxisLines()
    {
        var bounds = new Bounds3(new Vector3D<float>(0f, 0f, 0f), new Vector3D<float>(2f, 1f, 3f));
        var lines = DimensionGeometry.ForBounds(bounds);

        Assert.Equal(3, lines.Length);
        Assert.Equal(2f, Vector3D.Distance(lines[0].A, lines[0].B), 3);
        Assert.Equal(1f, Vector3D.Distance(lines[1].A, lines[1].B), 3);
        Assert.Equal(3f, Vector3D.Distance(lines[2].A, lines[2].B), 3);
        Assert.Equal(new[] { 0, 1, 2 }, lines.Select(l => l.Axis).ToArray());
        foreach (var line in lines)
        {
            Assert.Equal((line.A + line.B) * 0.5f, line.Midpoint);
            Assert.True(line.TickDirection.Length > 0f);
        }
        // Dimension lines sit outside the bounding box so they never overlap the mesh.
        Assert.True(lines[0].A.Z > bounds.Max.Z);
        Assert.True(lines[1].A.X < bounds.Min.X);
        Assert.True(lines[2].A.X > bounds.Max.X);
    }

    // ---------- Lens / sensor ----------

    [Fact]
    public void LensSpec_ComputesFieldOfViewFromFocalLengthAndSensor()
    {
        var spec = new LensSpec(8f, 12.8f, 9.6f);
        Assert.Equal(77.3196f, spec.HorizontalFovDegrees, 2);
        Assert.Equal(61.9275f, spec.VerticalFovDegrees, 2);
        Assert.Equal(90f, spec.DiagonalFovDegrees, 2);

        float focal = LensSpec.FocalLengthForVerticalFov(spec.VerticalFovDegrees, 9.6f);
        Assert.Equal(8f, focal, 2);
    }

    [Fact]
    public void LensSpec_Clamp_KeepsValuesInSupportedRange()
    {
        var clamped = new LensSpec(0f, 1000f, -5f).Clamp();
        Assert.Equal(1f, clamped.FocalLengthMm);
        Assert.Equal(200f, clamped.SensorWidthMm);
        Assert.Equal(0.5f, clamped.SensorHeightMm);
    }

    [Fact]
    public void LensPresets_ContainCommonMachineVisionSensors()
    {
        Assert.Equal(4, LensPresets.Sensors.Count);
        Assert.NotNull(LensPresets.Find("1/1.8"));
        Assert.NotNull(LensPresets.Find("1/2.8"));
        Assert.Null(LensPresets.Find("nope"));
        Assert.Null(LensPresets.Find(null));
    }

    // ---------- Parts library ----------

    [Fact]
    public void PartsLibrary_BuildsAllParts_RestingOnFloorWithMeshes()
    {
        Assert.Equal(8, PartsLibrary.All.Count);
        foreach (var definition in PartsLibrary.All)
        {
            var part = definition.Build();
            Assert.False(string.IsNullOrWhiteSpace(part.Name));
            var bounds = PickingService.GetWorldBounds(part);
            Assert.NotNull(bounds);
            Assert.InRange(bounds!.Value.Min.Y, -1e-3f, 1e-3f);
            Assert.True(bounds.Value.Size.X > 0f && bounds.Value.Size.Y > 0f && bounds.Value.Size.Z > 0f);
            Assert.NotEmpty(BomExporter.BuildRows(new[] { part }));
        }

        var carton = PartsLibrary.Find("carton")!.Build();
        Assert.NotNull(carton.Parametric);
        Assert.Equal("Parametric Box", BomExporter.BuildRows(new[] { carton })[0].Split(',')[1]);
        Assert.Null(PartsLibrary.Find("missing"));
    }

    // ---------- BOM export ----------

    [Fact]
    public void BomExporter_BuildsCsv_WithWorldMillimetresHierarchyAndEscaping()
    {
        var scene = new SceneService();
        var pallet = PartsLibrary.Find("pallet")!.Build();
        pallet.Name = "Pallet";
        scene.AddExisting(pallet);

        var cube = scene.AddExisting(SceneObjectViewModel.CreateParametric(
            "Box, \"A\"", ParametricPrimitive.CreateBox(0.4f, 0.3f, 0.2f, 0.006f)));
        cube.PositionX = 1.25f;

        var csv = BomExporter.ToCsv(scene.SceneObjects);
        var lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(BomExporter.Header, lines[0]);
        Assert.Equal(1 + 8 + 1, lines.Length);
        Assert.Contains(lines, l => l.StartsWith("\"Box, \"\"A\"\"\",Parametric Box,400,300,200,1250,0,0"));
        Assert.Contains(lines, l => l.Contains("Length=400;Height=300;Depth=200;Bevel=6"));
        Assert.Contains(lines, l => l.StartsWith("Pallet/Runner,Mesh,1000,100,100,"));
        Assert.Contains(lines, l => l.StartsWith("Pallet/Board,Mesh,1000,20,100,"));
    }

    [Fact]
    public void BomExporter_ExportCsv_WritesUtf8Bom()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        string path = Path.Combine(Path.GetTempPath(), $"vpc-bom-{Guid.NewGuid():N}.csv");
        try
        {
            BomExporter.ExportCsv(path, scene.SceneObjects);
            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.Length > 3);
            Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes.Take(3).ToArray());
            Assert.Contains("Cube,Mesh,1000,1000,1000", File.ReadAllText(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
