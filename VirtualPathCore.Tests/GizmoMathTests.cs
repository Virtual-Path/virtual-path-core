using Silk.NET.Maths;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class GizmoMathTests
{
    [Theory]
    [InlineData(0.37f, 0.25f, 0.25f)]
    [InlineData(0.38f, 0.25f, 0.5f)]
    [InlineData(-0.38f, 0.25f, -0.5f)]
    [InlineData(1.24f, 0.25f, 1.25f)]
    [InlineData(0.123f, 0f, 0.123f)]
    public void SnapValue_RoundsToNearestIncrement(float value, float step, float expected)
    {
        Assert.Equal(expected, GizmoMath.SnapValue(value, step), 4);
    }

    [Fact]
    public void GetAxes_WorldSpace_UsesGlobalAxesForTranslateAndRotate()
    {
        var world = Matrix4X4.CreateRotationZ(MathF.PI / 2) * Matrix4X4.CreateTranslation(3f, 4f, 5f);
        var axes = GizmoMath.GetAxes(world, GizmoSpace.World, GizmoMode.Translate);

        Assert.Equal(Vector3D<float>.UnitX, axes[0]);
        Assert.Equal(Vector3D<float>.UnitY, axes[1]);
        Assert.Equal(Vector3D<float>.UnitZ, axes[2]);
    }

    [Fact]
    public void GetAxes_LocalSpace_FollowsObjectRotationAndStripsScale()
    {
        var world = Matrix4X4.CreateScale(2f, 1f, 1f) * Matrix4X4.CreateRotationZ(MathF.PI / 2) * Matrix4X4.CreateTranslation(5f, 0f, 0f);
        var axes = GizmoMath.GetAxes(world, GizmoSpace.Local, GizmoMode.Translate);

        Assert.Equal(0f, axes[0].X, 4);
        Assert.Equal(1f, axes[0].Y, 4);
        Assert.Equal(0f, axes[0].Z, 4);
        Assert.Equal(-1f, axes[1].X, 4);
        Assert.Equal(0f, axes[1].Y, 4);
        Assert.Equal(1f, axes[2].Z, 4);
        foreach (var axis in axes)
            Assert.Equal(1f, axis.Length, 4);
    }

    [Fact]
    public void GetAxes_ScaleMode_AlwaysUsesLocalAxes()
    {
        var world = Matrix4X4.CreateRotationZ(MathF.PI / 2);
        var axes = GizmoMath.GetAxes(world, GizmoSpace.World, GizmoMode.Scale);

        Assert.Equal(1f, axes[0].Y, 4);
        Assert.Equal(-1f, axes[1].X, 4);
    }

    [Fact]
    public void GetRotationMatrix_KeepsOnlyOrientation()
    {
        var world = Matrix4X4.CreateScale(3f, 4f, 5f) * Matrix4X4.CreateRotationZ(MathF.PI / 2) * Matrix4X4.CreateTranslation(10f, 20f, 30f);
        var rotation = GizmoMath.GetRotationMatrix(world);

        Assert.Equal(0f, rotation.M11, 4);
        Assert.Equal(1f, rotation.M12, 4);
        Assert.Equal(-1f, rotation.M21, 4);
        Assert.Equal(0f, rotation.M22, 4);
        Assert.Equal(1f, rotation.M33, 4);
        Assert.Equal(0f, rotation.M41, 4);
        Assert.Equal(0f, rotation.M42, 4);
        Assert.Equal(0f, rotation.M43, 4);
    }

    [Fact]
    public void ProjectDeltaOnAxis_ReturnsPixelsAlongNormalizedAxis()
    {
        Assert.Equal(10f, GizmoMath.ProjectDeltaOnAxis(new Vector2D<float>(10, 5), new Vector2D<float>(2, 0)), 4);
        Assert.Equal(-5f, GizmoMath.ProjectDeltaOnAxis(new Vector2D<float>(10, 5), new Vector2D<float>(0, -3)), 4);
        Assert.Equal(0f, GizmoMath.ProjectDeltaOnAxis(new Vector2D<float>(10, 5), new Vector2D<float>(0, 0)), 4);
    }

    [Fact]
    public void TrySolvePlane_SolvesOrthogonalAndSkewedScreenBases()
    {
        Assert.True(GizmoMath.TrySolvePlane(new Vector2D<float>(50, 25), new Vector2D<float>(100, 0), new Vector2D<float>(0, 50), out float u1, out float v1));
        Assert.Equal(0.5f, u1, 4);
        Assert.Equal(0.5f, v1, 4);

        Assert.True(GizmoMath.TrySolvePlane(new Vector2D<float>(150, 50), new Vector2D<float>(100, 0), new Vector2D<float>(100, 100), out float u2, out float v2));
        Assert.Equal(1f, u2, 4);
        Assert.Equal(0.5f, v2, 4);
    }

    [Fact]
    public void TrySolvePlane_ReturnsFalseWhenPlaneIsEdgeOn()
    {
        Assert.False(GizmoMath.TrySolvePlane(new Vector2D<float>(10, 10), new Vector2D<float>(100, 0), new Vector2D<float>(50, 0), out _, out _));
    }

    [Fact]
    public void RotationDelta_RespectsSignAndSnapsToFifteenDegrees()
    {
        float step = 15f * MathF.PI / 180f;
        float start = 0.1f;
        float current = start + 20f * MathF.PI / 180f;

        Assert.Equal(20f * MathF.PI / 180f, GizmoMath.RotationDelta(start, current, 1f, snap: false), 4);
        Assert.Equal(step, GizmoMath.RotationDelta(start, current, 1f, snap: true), 4);
        Assert.Equal(-step, GizmoMath.RotationDelta(start, current, -1f, snap: true), 4);
        Assert.Equal(2f * step, GizmoMath.RotationDelta(start, start + 29f * MathF.PI / 180f, 1f, snap: true), 4);
    }

    [Fact]
    public void ScaleAxis_ScalesOnlyTheDraggedAxis()
    {
        var start = new Vector3D<float>(1, 2, 3);
        var result = GizmoMath.ScaleAxis(start, 1, 1.5f, snap: false);

        Assert.Equal(1f, result.X, 4);
        Assert.Equal(3f, result.Y, 4);
        Assert.Equal(3f, result.Z, 4);
    }

    [Fact]
    public void ScaleAxis_SnapsResultingComponentToTenthsAndNeverCollapses()
    {
        var start = new Vector3D<float>(1, 2, 3);
        var snapped = GizmoMath.ScaleAxis(start, 1, 1.37f, snap: true);
        Assert.Equal(2.7f, snapped.Y, 3);

        var tiny = GizmoMath.ScaleAxis(start, 0, 0.0001f, snap: true);
        Assert.Equal(GizmoMath.ScaleSnap, tiny.X, 4);
    }

    [Fact]
    public void ScaleAxis_ClampsFactorToSupportedRange()
    {
        var start = new Vector3D<float>(1, 1, 1);
        Assert.Equal(0.05f, GizmoMath.ScaleAxis(start, 0, 0.001f, snap: false).X, 4);
        Assert.Equal(100f, GizmoMath.ScaleAxis(start, 2, 1000f, snap: false).Z, 4);
    }

    [Fact]
    public void ComputeLocalRotation_WorldSpace_RotatesAroundWorldAxisAfterStart()
    {
        var start = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, MathF.PI / 4);
        var delta = MathF.PI / 2;
        var rotX = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitX, delta);

        var result = GizmoMath.ComputeLocalRotation(start, 0, Vector3D<float>.UnitX, delta, GizmoSpace.World, null);

        var expected = Vector3D.Transform(Vector3D.Transform(Vector3D<float>.UnitY, start), rotX);
        var actual = Vector3D.Transform(Vector3D<float>.UnitY, result);
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
    }

    [Fact]
    public void ComputeLocalRotation_LocalSpace_KeepsOwnAxisFixed()
    {
        var start = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, MathF.PI / 4);
        var delta = MathF.PI / 2;

        var result = GizmoMath.ComputeLocalRotation(start, 0, Vector3D<float>.UnitX, delta, GizmoSpace.Local, null);

        // The object's local X axis must not move in world space.
        var axisBefore = Vector3D.Transform(Vector3D<float>.UnitX, start);
        var axisAfter = Vector3D.Transform(Vector3D<float>.UnitX, result);
        Assert.Equal(axisBefore.X, axisAfter.X, 4);
        Assert.Equal(axisBefore.Y, axisAfter.Y, 4);
        Assert.Equal(axisBefore.Z, axisAfter.Z, 4);

        // Local Y tilts into local Z under a +90° local X rotation.
        var yAfter = Vector3D.Transform(Vector3D<float>.UnitY, result);
        var zBefore = Vector3D.Transform(Vector3D<float>.UnitZ, start);
        Assert.Equal(zBefore.X, yAfter.X, 4);
        Assert.Equal(zBefore.Y, yAfter.Y, 4);
        Assert.Equal(zBefore.Z, yAfter.Z, 4);
    }

    [Fact]
    public void ComputeLocalRotation_WorldSpace_WithParent_AppliesRotationInWorldFrame()
    {
        var parent = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitZ, MathF.PI / 2);
        var start = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, MathF.PI / 4);
        var delta = MathF.PI / 2;
        var rotX = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitX, delta);

        var result = GizmoMath.ComputeLocalRotation(start, 0, Vector3D<float>.UnitX, delta, GizmoSpace.World, GizmoMath.Invert(parent));

        // World orientation = parent applied after the new local rotation.
        var expected = Vector3D.Transform(Vector3D.Transform(Vector3D.Transform(Vector3D<float>.UnitY, start), parent), rotX);
        var actual = Vector3D.Transform(Vector3D.Transform(Vector3D<float>.UnitY, result), parent);
        Assert.Equal(expected.X, actual.X, 4);
        Assert.Equal(expected.Y, actual.Y, 4);
        Assert.Equal(expected.Z, actual.Z, 4);
    }

    [Fact]
    public void PolygonArea_IsZeroForEdgeOnQuad()
    {
        var square = new[]
        {
            new Vector2D<float>(0, 0),
            new Vector2D<float>(10, 0),
            new Vector2D<float>(10, 10),
            new Vector2D<float>(0, 10)
        };
        var line = new[]
        {
            new Vector2D<float>(0, 0),
            new Vector2D<float>(10, 0),
            new Vector2D<float>(10, 0),
            new Vector2D<float>(0, 0)
        };

        Assert.Equal(100f, GizmoMath.PolygonArea(square), 3);
        Assert.Equal(0f, GizmoMath.PolygonArea(line), 3);
    }

    [Fact]
    public void PointInPolygon_And_DistanceToPolygon_WorkOnScreenQuad()
    {
        var quad = new[]
        {
            new Vector2D<float>(0, 0),
            new Vector2D<float>(10, 0),
            new Vector2D<float>(10, 10),
            new Vector2D<float>(0, 10)
        };

        Assert.True(GizmoMath.PointInPolygon(new Vector2D<float>(5, 5), quad));
        Assert.False(GizmoMath.PointInPolygon(new Vector2D<float>(15, 5), quad));
        Assert.Equal(5f, GizmoMath.DistanceToPolygon(new Vector2D<float>(5, 5), quad), 4);
        Assert.Equal(5f, GizmoMath.DistanceToPolygon(new Vector2D<float>(15, 5), quad), 4);
        Assert.Equal(2f, GizmoMath.DistanceToSegment(new Vector2D<float>(5, 2), new Vector2D<float>(0, 0), new Vector2D<float>(10, 0)), 4);
    }
}
