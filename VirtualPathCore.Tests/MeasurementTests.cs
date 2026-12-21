using System;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class MeasurementTests
{
    private static Camera MakeCamera(Vector3D<float>? position = null, bool lookAtOrigin = false)
    {
        var camera = new Camera
        {
            Position = position ?? new Vector3D<float>(0f, 0f, 8f),
            Fov = 45f,
            Width = 800,
            Height = 600
        };
        if (lookAtOrigin)
            camera.LookAt(Vector3D<float>.Zero);
        return camera;
    }

    [Fact]
    public void MeasurementOverlay_TracksSegmentsPendingPreview_AndNotifies()
    {
        var overlay = new MeasurementOverlay();
        int changes = 0;
        overlay.Changed += () => changes++;

        overlay.SetPending(new Vector3D<float>(0, 0, 0), new Vector3D<float>(1, 0, 0));
        Assert.True(overlay.HasPending);
        Assert.Equal(new Vector3D<float>(1, 0, 0), overlay.PreviewB);

        overlay.SetPreview(new Vector3D<float>(2, 0, 0));
        Assert.Equal(new Vector3D<float>(2, 0, 0), overlay.PreviewB);

        overlay.Add(new MeasurementData(new Vector3D<float>(0, 0, 0), new Vector3D<float>(3, 4, 0)));
        Assert.False(overlay.HasPending);
        Assert.Null(overlay.PreviewB);
        Assert.Single(overlay.Segments);
        Assert.Equal(5f, overlay.Segments[0].Distance, 4);

        Assert.True(overlay.RemoveAt(0));
        Assert.False(overlay.RemoveAt(5));
        Assert.Empty(overlay.Segments);

        overlay.SetAll(new[] { new MeasurementData(Vector3D<float>.Zero, Vector3D<float>.UnitX) });
        Assert.Single(overlay.Segments);
        overlay.Clear();
        Assert.Empty(overlay.Segments);
        Assert.Equal(6, changes);
    }

    [Fact]
    public void SnapPicking_SnapsToCubeVertex_WhenClickingNearIt()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var camera = MakeCamera();
        var corner = new Vector3D<float>(0.5f, 0.5f, 0.5f);
        var screen = PickingService.Project(corner, camera, 800, 600);
        Assert.NotNull(screen);

        // Offset 5 px diagonally *into* the silhouette so the ray still hits the cube.
        var pick = SnapPicking.Pick(scene, camera, 800, 600, screen!.Value.X - 3f, screen.Value.Y + 4f, 12f);
        Assert.NotNull(pick);
        Assert.True(pick!.Value.Kind == SnapKind.Vertex,
            $"kind={pick.Value.Kind} point={pick.Value.Point} dist={pick.Value.Distance} screen={screen.Value}");
        Assert.Equal(0.5f, pick.Value.Point.X, 3);
        Assert.Equal(0.5f, pick.Value.Point.Y, 3);
        Assert.Equal(0.5f, pick.Value.Point.Z, 3);
        Assert.Equal(Vector3D.Distance(camera.Position, corner), pick.Value.Distance, 2);
        Assert.NotNull(pick.Value.Object);
    }

    [Fact]
    public void SnapPicking_SnapsToEdgeMidpoint()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var camera = MakeCamera();
        var midpoint = new Vector3D<float>(0f, 0.5f, 0.5f);
        var screen = PickingService.Project(midpoint, camera, 800, 600)!.Value;

        var pick = SnapPicking.Pick(scene, camera, 800, 600, screen.X, screen.Y, 12f);
        Assert.NotNull(pick);
        Assert.Equal(SnapKind.EdgeMidpoint, pick!.Value.Kind);
        Assert.Equal(0f, pick.Value.Point.X, 3);
        Assert.Equal(0.5f, pick.Value.Point.Y, 3);
    }

    [Fact]
    public void SnapPicking_FallsBackToSurfaceHit_WhenNoFeatureInRange()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var camera = MakeCamera();
        var surfacePoint = new Vector3D<float>(0.25f, 0.1f, 0.5f);
        var screen = PickingService.Project(surfacePoint, camera, 800, 600)!.Value;

        var pick = SnapPicking.Pick(scene, camera, 800, 600, screen.X, screen.Y, 12f);
        Assert.NotNull(pick);
        Assert.Equal(SnapKind.Surface, pick!.Value.Kind);
        Assert.Equal(0.25f, pick.Value.Point.X, 2);
        Assert.Equal(0.1f, pick.Value.Point.Y, 2);
        Assert.Equal(0.5f, pick.Value.Point.Z, 2);
    }

    [Fact]
    public void SnapPicking_DoesNotSnapToHiddenBackVertex()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var camera = MakeCamera();
        // Front-top-right and back-top-right corners project to nearby pixels; clicking
        // slightly off the front corner must snap to the front one, not the hidden back one.
        var front = new Vector3D<float>(0.5f, 0.5f, 0.5f);
        var back = new Vector3D<float>(0.5f, 0.5f, -0.5f);
        var frontScreen = PickingService.Project(front, camera, 800, 600)!.Value;
        var backScreen = PickingService.Project(back, camera, 800, 600)!.Value;
        // Choose a pixel between the two projections (closer to front if needed).
        float clickX = frontScreen.X + (backScreen.X - frontScreen.X) * 0.25f;
        float clickY = frontScreen.Y + (backScreen.Y - frontScreen.Y) * 0.25f;

        var pick = SnapPicking.Pick(scene, camera, 800, 600, clickX, clickY, 16f);
        Assert.NotNull(pick);
        Assert.True(pick!.Value.Point.Z > 0f, $"snapped to hidden back vertex z={pick.Value.Point.Z}");
    }

    [Fact]
    public void SnapPicking_ReturnsGroundPlane_WhenRayMissesScene()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var camera = MakeCamera(new Vector3D<float>(0f, 2f, 8f), lookAtOrigin: true);
        var groundPoint = new Vector3D<float>(2f, 0f, 1f);
        var screen = PickingService.Project(groundPoint, camera, 800, 600);
        Assert.NotNull(screen);

        var pick = SnapPicking.Pick(scene, camera, 800, 600, screen!.Value.X, screen.Value.Y, 12f);
        Assert.NotNull(pick);
        Assert.Equal(SnapKind.Ground, pick!.Value.Kind);
        Assert.Equal(2f, pick.Value.Point.X, 2);
        Assert.Equal(0f, pick.Value.Point.Y, 3);
        Assert.Equal(1f, pick.Value.Point.Z, 2);
        Assert.Null(pick.Value.Object);
    }

    [Fact]
    public void SnapPicking_OnObjectFacingCamera_ReturnsSurfaceOrFaceCenter()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        cube.PositionZ = 1f;
        var camera = MakeCamera();
        // Project the centre of the front face: either the surface or a face centre snap is valid.
        var screen = PickingService.Project(new Vector3D<float>(0f, 0f, 1.5f), camera, 800, 600)!.Value;
        var pick = SnapPicking.Pick(scene, camera, 800, 600, screen.X, screen.Y, 12f);
        Assert.NotNull(pick);
        Assert.True(pick!.Value.Kind is SnapKind.Surface or SnapKind.FaceCenter or SnapKind.EdgeMidpoint);
        Assert.Equal(1.5f, pick.Value.Point.Z, 2);
        Assert.Same(cube, pick.Value.Object);
    }

    [Fact]
    public void MeasurementEntry_FormatsDistanceAndDeltas_InActiveUnit()
    {
        UnitService.SetUnit("mm");
        try
        {
            var entry = new MeasurementEntry(new Vector3D<float>(0f, 0f, 0f), new Vector3D<float>(0.3f, 0.4f, 0f));
            Assert.Equal("500 mm", entry.Label);
            Assert.Contains("ΔX 300 mm", entry.DeltaText);
            Assert.Contains("ΔY 400 mm", entry.DeltaText);
            Assert.Equal(new Vector3D<float>(0.15f, 0.2f, 0f), entry.Midpoint);

            UnitService.SetUnit("m");
            entry.RefreshLabel();
            Assert.Equal("0.5 m", entry.Label);
            Assert.Contains("ΔX 0.3 m", entry.DeltaText);

            var data = entry.ToData();
            Assert.Equal(0.4f, data.B[1], 3);
            entry.UpdateScreen(new Vector2D<float>(100f, 80f));
            Assert.True(entry.IsLabelVisible);
            Assert.True(entry.ScreenX > 100);
            entry.UpdateScreen(null);
            Assert.False(entry.IsLabelVisible);
        }
        finally
        {
            UnitService.SetUnit("mm");
        }
    }
}
