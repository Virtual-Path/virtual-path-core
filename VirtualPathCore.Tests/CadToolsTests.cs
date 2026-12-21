using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class CadToolsTests
{
    public CadToolsTests()
    {
        UnitService.SetUnit(UnitService.Millimeters);
    }

    // ---------- Units ----------

    [Fact]
    public void UnitService_DefaultsToMillimetres_AndConvertsBothWays()
    {
        UnitService.SetUnit("mm");
        Assert.Equal("mm", UnitService.Unit);
        Assert.Equal(1000f, UnitService.ToDisplay(1f), 3);
        Assert.Equal(0.25f, UnitService.FromDisplay(250f), 4);
        Assert.Equal("250 mm", UnitService.Format(0.25f));

        UnitService.SetUnit("m");
        Assert.Equal(1f, UnitService.ToDisplay(1f), 3);
        Assert.Equal("0.25 m", UnitService.Format(0.25f));
        UnitService.SetUnit("mm");
    }

    [Fact]
    public void UnitService_InvalidInput_FallsBackToMillimetres()
    {
        UnitService.SetUnit(null);
        Assert.Equal("mm", UnitService.Unit);
        UnitService.SetUnit("furlong");
        Assert.Equal("mm", UnitService.Unit);
    }

    [Fact]
    public void ViewModel_DisplayPositionAndBounds_FollowUnit()
    {
        UnitService.SetUnit("mm");
        var cube = SceneObjectViewModel.CreateCube("Cube");
        cube.PositionX = 0.5f;
        cube.PositionY = 0.25f;
        cube.PositionZ = -0.125f;

        Assert.Equal(500f, cube.PositionXDisplay, 3);
        Assert.Equal(250f, cube.PositionYDisplay, 3);
        Assert.Equal(-125f, cube.PositionZDisplay, 3);
        Assert.Equal("1000 mm", cube.BoundsXText);

        cube.PositionYDisplay = 750f; // 0.75 m
        Assert.Equal(0.75f, cube.PositionY, 4);
        Assert.Equal("1000 mm", cube.BoundsXText); // 1 m cube

        UnitService.SetUnit("m");
        cube.RefreshUnits();
        Assert.Equal(0.5f, cube.PositionXDisplay, 4);
        Assert.Equal("1 m", cube.BoundsXText);
        UnitService.SetUnit("mm");
    }

    // ---------- Bounds / placement ----------

    [Fact]
    public void GetWorldBounds_ReflectsTransformAndChildren()
    {
        var scene = new SceneService();
        var parent = scene.AddCube("Parent");
        parent.PositionX = 2f;
        parent.ScaleX = 2f; // cube is 1 m wide → 2 m
        var bounds = PickingService.GetWorldBounds(parent);
        Assert.NotNull(bounds);
        Assert.Equal(1f, bounds!.Value.Min.X, 3);
        Assert.Equal(3f, bounds.Value.Max.X, 3);
        Assert.Equal(1f, bounds.Value.Size.Y, 3); // 1 m cube (MeshFactory half-extent 0.5)

        var child = SceneObjectViewModel.CreateCube("Child");
        child.PositionX = 3f; // local 3 → world 5 when parented? parent scale affects local position
        parent.AddChildViewModel(child);
        var withChild = PickingService.GetWorldBounds(parent)!.Value;
        Assert.True(withChild.Max.X > bounds.Value.Max.X);
    }

    [Fact]
    public void FloorOffset_CenterXzOffset_AndAlignOffsets_RoundTrip()
    {
        var b = new Bounds3(new Vector3D<float>(1f, 2f, -3f), new Vector3D<float>(3f, 5f, 1f));
        var floor = CadPlacement.FloorOffset(b);
        Assert.Equal(new Vector3D<float>(0f, -2f, 0f), floor);
        var center = CadPlacement.CenterXzOffset(b);
        Assert.Equal(-2f, center.X, 3);
        Assert.Equal(0f, center.Y, 3);
        Assert.Equal(1f, center.Z, 3);

        var item = new Bounds3(new Vector3D<float>(0f, 0f, 0f), new Vector3D<float>(2f, 2f, 2f));
        var union = new Bounds3(new Vector3D<float>(0f, 0f, 0f), new Vector3D<float>(10f, 2f, 2f));
        var alignMax = CadPlacement.AlignOffset(item, union, 0, AlignEdge.Max);
        Assert.Equal(8f, alignMax.X, 3);
        var alignCenter = CadPlacement.AlignOffset(item, union, 0, AlignEdge.Center);
        Assert.Equal(4f, alignCenter.X, 3);
        var alignMin = CadPlacement.AlignOffset(item, union, 0, AlignEdge.Min);
        Assert.Equal(0f, alignMin.X, 3);
    }

    [Fact]
    public void DistributeOffsets_EqualiseGaps_KeepingOuterObjectsFixed()
    {
        var bounds = new[]
        {
            new Bounds3(new Vector3D<float>(0f, 0f, 0f), new Vector3D<float>(1f, 1f, 1f)),
            new Bounds3(new Vector3D<float>(2f, 0f, 0f), new Vector3D<float>(3f, 1f, 1f)),
            new Bounds3(new Vector3D<float>(10f, 0f, 0f), new Vector3D<float>(11f, 1f, 1f)),
        };
        var offsets = CadPlacement.DistributeOffsets(bounds, 0);
        Assert.Equal(3, offsets.Length);
        Assert.Equal(0f, offsets[0].X, 3);
        Assert.Equal(0f, offsets[2].X, 3);
        // Total span 11 - 0 = 11, sizes 3, gaps = (11 - 3) / 2 = 4 → middle starts at 5.
        Assert.Equal(3f, offsets[1].X, 3);
    }

    [Fact]
    public void DistributeOffsets_NeedsAtLeastThreeObjects()
    {
        var offsets = CadPlacement.DistributeOffsets(new[]
        {
            new Bounds3(Vector3D<float>.Zero, Vector3D<float>.One),
            new Bounds3(Vector3D<float>.One, Vector3D<float>.One * 2f)
        }, 2);
        Assert.All(offsets, o => Assert.Equal(Vector3D<float>.Zero, o));
    }

    // ---------- Arrays ----------

    [Fact]
    public void LinearOffsets_AreMultiplesOfSpacing_WithoutOriginal()
    {
        var offsets = CadArrayMath.LinearOffsets(4, new Vector3D<float>(0.5f, 0f, -0.25f));
        Assert.Equal(3, offsets.Length);
        Assert.Equal(0.5f, offsets[0].X, 4);
        Assert.Equal(-0.25f, offsets[0].Z, 4);
        Assert.Equal(1.5f, offsets[2].X, 4);
        Assert.Equal(-0.75f, offsets[2].Z, 4);
    }

    [Fact]
    public void CircularCopyAngles_FullCircleDividesByCount_PartialSweepByCountMinusOne()
    {
        var full = CadArrayMath.CircularCopyAngles(4, 360f);
        Assert.Equal(3, full.Length);
        Assert.Equal(MathF.PI / 2f, full[0], 4);
        Assert.Equal(MathF.PI * 1.5f, full[2], 4);

        var partial = CadArrayMath.CircularCopyAngles(3, 90f);
        Assert.Equal(2, partial.Length);
        Assert.Equal(MathF.PI / 4f, partial[0], 4);
        Assert.Equal(MathF.PI / 2f, partial[1], 4);
    }

    [Fact]
    public void CircularCopyAngles_ClampsToMaxInstances()
    {
        Assert.Equal(CadArrayMath.MaxInstances - 1, CadArrayMath.CircularCopyAngles(99999, 360f).Length);
        Assert.Equal(CadArrayMath.MaxInstances - 1, CadArrayMath.LinearOffsets(99999, Vector3D<float>.UnitX).Length);
        Assert.Empty(CadArrayMath.CircularCopyAngles(1, 360f));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void RotateAroundAxis_MatchesQuaternionRotation(int axis)
    {
        var point = new Vector3D<float>(1.3f, -0.7f, 2.1f);
        float angle = 0.9f;
        var viaQuaternion = Vector3D.Transform(point, Quaternion<float>.CreateFromAxisAngle(CadArrayMath.AxisUnit(axis), angle));
        var viaHelper = CadArrayMath.RotateAroundAxis(point, axis, angle);
        Assert.Equal(viaQuaternion.X, viaHelper.X, 3);
        Assert.Equal(viaQuaternion.Y, viaHelper.Y, 3);
        Assert.Equal(viaQuaternion.Z, viaHelper.Z, 3);
    }

    [Fact]
    public void WorldRotation_MatchesWorldMatrix_AcrossParentChain()
    {
        var scene = new SceneService();
        var parent = scene.AddCube("Parent");
        var child = SceneObjectViewModel.CreateCube("Child");
        parent.AddChildViewModel(child);
        parent.PositionX = 1.5f;
        parent.RotationX = 30f;
        parent.RotationY = 50f;
        parent.RotationZ = 10f;
        child.PositionX = 0.4f;
        child.PositionZ = -0.2f;
        child.RotationY = 35f;
        child.RotationX = -15f;

        var local = new Vector3D<float>(0.2f, 0.3f, -0.1f);
        var viaMatrix = Vector3D.Transform(local, child.SceneObject.Transform.WorldMatrix);
        var viaQuaternion = child.WorldPosition + Vector3D.Transform(local, child.WorldRotation);

        Assert.Equal(viaMatrix.X, viaQuaternion.X, 3);
        Assert.Equal(viaMatrix.Y, viaQuaternion.Y, 3);
        Assert.Equal(viaMatrix.Z, viaQuaternion.Z, 3);
    }

    [Fact]
    public void LocalPositionForWorld_HandlesParentedObject()
    {
        var scene = new SceneService();
        var parent = scene.AddCube("Parent");
        parent.PositionX = 2f;
        parent.RotationY = 90f;
        var child = SceneObjectViewModel.CreateCube("Child");
        parent.AddChildViewModel(child);
        child.PositionX = 1f;

        // Local +X under a +90° Y rotation points along world -Z.
        var world = child.WorldPosition;
        Assert.Equal(2f, world.X, 3);
        Assert.Equal(-1f, world.Z, 3);

        // World point (2, 0, 1) is local (-1, 0, 0) in the parent's frame.
        var local = child.LocalPositionForWorld(new Vector3D<float>(2f, 0f, 1f));
        Assert.Equal(-1f, local.X, 3);
        Assert.Equal(0f, local.Y, 3);
        Assert.Equal(0f, local.Z, 3);
    }

    [Fact]
    public void CircularRotation_CompositionMatchesWorldRotationSemantics()
    {
        // Rotations about different axes so the order matters.
        var baseRot = new Quaternion<float>(0f, 0.3826834f, 0f, 0.9238795f); // 45° about Y
        const float angle = MathF.PI / 2f;
        var qDelta = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitX, angle);

        var local = new Vector3D<float>(1f, 0.2f, -0.3f);
        var stepwise = Vector3D.Transform(Vector3D.Transform(local, baseRot), qDelta);
        // Applying the world-space sweep after the object's rotation is qDelta * baseRot.
        var single = Vector3D.Transform(local, qDelta * baseRot);
        Assert.Equal(stepwise.X, single.X, 3);
        Assert.Equal(stepwise.Y, single.Y, 3);
        Assert.Equal(stepwise.Z, single.Z, 3);
    }

    // ---------- Parametric primitives ----------

    [Theory]
    [InlineData(ParametricKind.Box)]
    [InlineData(ParametricKind.Cylinder)]
    [InlineData(ParametricKind.Tube)]
    [InlineData(ParametricKind.Prism)]
    public void ParametricPrimitive_BuildMesh_HasOutwardWinding(ParametricKind kind)
    {
        var primitive = kind switch
        {
            ParametricKind.Cylinder => ParametricPrimitive.CreateCylinder(0.2f, 0.6f, 0.02f, 24),
            ParametricKind.Tube => ParametricPrimitive.CreateTube(0.25f, 0.15f, 0.4f, 24),
            ParametricKind.Prism => ParametricPrimitive.CreatePrism(6, 0.2f, 0.5f),
            _ => ParametricPrimitive.CreateBox(0.6f, 0.3f, 0.4f, 0.02f)
        };
        var mesh = primitive.BuildMesh();
        Assert.NotEmpty(mesh.Indices);
        Assert.Equal(0, mesh.Indices.Length % 3);

        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]].Position;
            var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            var face = Vector3D.Cross(b - a, c - a);
            if (face.LengthSquared < 1e-14f) continue;
            var avg = mesh.Vertices[mesh.Indices[i]].Normal + mesh.Vertices[mesh.Indices[i + 1]].Normal + mesh.Vertices[mesh.Indices[i + 2]].Normal;
            if (avg.LengthSquared < 1e-12f) continue;
            float dot = Vector3D.Dot(Vector3D.Normalize(face), Vector3D.Normalize(avg));
            Assert.True(dot > 0.001f, $"{kind} triangle {i / 3} wound inward (dot={dot:F4})");
        }
    }

    [Fact]
    public void ParametricBox_MeshMatchesRequestedDimensions_NotScale()
    {
        var vm = SceneObjectViewModel.CreateParametric("Box", ParametricPrimitive.CreateBox(0.8f, 0.2f, 0.5f, 0f));
        var bounds = vm.WorldBounds!.Value;
        Assert.Equal(0.8f, bounds.Size.X, 3);
        Assert.Equal(0.2f, bounds.Size.Y, 3);
        Assert.Equal(0.5f, bounds.Size.Z, 3);
        Assert.Equal(1f, vm.ScaleX, 4);
        Assert.Equal(1f, vm.ScaleY, 4);
        Assert.Equal(1f, vm.ScaleZ, 4);
    }

    [Fact]
    public void ParametricBox_EditingLengthDisplay_RegeneratesMeshAndIsUndoable()
    {
        var scene = new SceneService();
        var vm = scene.AddExisting(SceneObjectViewModel.CreateParametric("Block", ParametricPrimitive.CreateBox(0.4f, 0.4f, 0.4f, 0.01f)));
        var manager = UndoRedoManager.Instance;
        manager.Clear();
        manager.RecordingEnabled = true;
        try
        {
            UnitService.SetUnit("mm");
            Assert.True(vm.HasParametric);
            Assert.True(vm.IsParametricBox);
            Assert.Equal(400f, vm.ParamBoxXDisplay, 3);
            Assert.Equal(10f, vm.ParamBevelDisplay, 3);

            var oldBlueprint = vm.SceneObject.MeshBlueprint;
            vm.ParamBoxXDisplay = 800f; // 800 mm = 0.8 m
            Assert.Equal(0.8f, vm.Parametric!.SizeX, 4);
            Assert.NotSame(oldBlueprint, vm.SceneObject.MeshBlueprint);
            Assert.Equal(0.8f, vm.WorldBounds!.Value.Size.X, 3);
            Assert.Equal(0.4f, vm.WorldBounds.Value.Size.Y, 3);
            // Transform is untouched: dimensions come from the regenerated mesh.
            Assert.Equal(1f, vm.ScaleX, 4);

            manager.Undo();
            Assert.Equal(0.4f, vm.Parametric!.SizeX, 4);
            Assert.Equal(0.4f, vm.WorldBounds!.Value.Size.X, 3);
            vm.Refresh();

            manager.Redo();
            Assert.Equal(0.8f, vm.Parametric!.SizeX, 4);
            Assert.Equal(0.8f, vm.WorldBounds!.Value.Size.X, 3);
        }
        finally
        {
            manager.Clear();
            UnitService.SetUnit("mm");
        }
    }

    [Fact]
    public void ParametricTube_InnerRadiusIsClampedBelowOuterRadius()
    {
        var vm = SceneObjectViewModel.CreateParametric("Tube", ParametricPrimitive.CreateTube(0.15f, 0.05f, 0.3f));
        vm.ParamInnerRadiusDisplay = 500f; // 500 mm > outer radius 150 mm
        Assert.True(vm.Parametric!.InnerRadius < vm.Parametric.Radius);
        Assert.True(vm.WorldBounds!.Value.Size.X <= 0.3001f);
    }

    [Fact]
    public void ParametricClone_HasIndependentParameters()
    {
        var scene = new SceneService();
        var original = scene.AddExisting(SceneObjectViewModel.CreateParametric("Cyl", ParametricPrimitive.CreateCylinder(0.1f, 0.2f)));
        var copy = original.Clone();
        copy.ParamRadiusDisplay = 250f; // 0.25 m
        Assert.Equal(0.1f, original.Parametric!.Radius, 4);
        Assert.Equal(0.25f, copy.Parametric!.Radius, 4);
        Assert.NotSame(original.Parametric, copy.Parametric);
    }

    [Fact]
    public void ParametricPrism_SidesChangeUpdatesFacetCount()
    {
        var vm = SceneObjectViewModel.CreateParametric("Prism", ParametricPrimitive.CreatePrism(4, 0.2f, 0.4f));
        var triangles4 = vm.SceneObject.MeshBlueprint!.Indices.Length / 3;
        vm.ParamSides = 8;
        var triangles8 = vm.SceneObject.MeshBlueprint!.Indices.Length / 3;
        Assert.Equal(4 * 4, triangles4); // 4 side quads + 4 base triangles (top/bottom fan = 2*sides)
        Assert.Equal(8 * 4, triangles8);
    }

    // ---------- Project persistence ----------

    [Fact]
    public void ProjectService_RoundTripsParametricObjectsAndMeasurements()
    {
        var scene = new SceneService();
        var block = scene.AddExisting(SceneObjectViewModel.CreateParametric("Bracket", ParametricPrimitive.CreateBox(0.6f, 0.2f, 0.3f, 0.02f)));
        block.PositionX = 1.25f;
        var tube = scene.AddExisting(SceneObjectViewModel.CreateParametric("Bushing", ParametricPrimitive.CreateTube(0.12f, 0.08f, 0.25f)));

        string path = Path.Combine(Path.GetTempPath(), $"vp-cad-{Guid.NewGuid():N}.vpproj");
        try
        {
            var measurements = new List<ProjectMeasurementData>
            {
                new() { A = new[] { 0f, 0f, 0f }, B = new[] { 1f, 0.5f, 0f } }
            };
            ProjectService.Save(path, scene.SceneObjects.ToList(), null, "cad", measurements);
            var loaded = ProjectService.LoadWithMeasurements(path);

            Assert.Equal(2, loaded.Roots.Count);
            var loadedBlock = loaded.Roots.Single(r => r.Name == "Bracket");
            Assert.True(loadedBlock.HasParametric);
            Assert.Equal(ParametricKind.Box, loadedBlock.Parametric!.Kind);
            Assert.Equal(0.6f, loadedBlock.Parametric.SizeX, 3);
            Assert.Equal(0.02f, loadedBlock.Parametric.Bevel, 4);
            Assert.Equal(1.25f, loadedBlock.PositionX, 3);
            Assert.Equal(0.6f, loadedBlock.WorldBounds!.Value.Size.X, 3);

            var loadedTube = loaded.Roots.Single(r => r.Name == "Bushing");
            Assert.Equal(ParametricKind.Tube, loadedTube.Parametric!.Kind);
            Assert.Equal(0.08f, loadedTube.Parametric.InnerRadius, 4);
            Assert.NotSame(loadedBlock.Parametric, tube.Parametric);

            Assert.Single(loaded.Measurements);
            Assert.Equal(1f, loaded.Measurements[0].B[0], 3);
            Assert.Equal(0.5f, loaded.Measurements[0].B[1], 3);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ProjectService_RegeneratesMissingParametricMeshOnLoad()
    {
        string path = Path.Combine(Path.GetTempPath(), $"vp-cad-mesh-{Guid.NewGuid():N}.vpproj");
        try
        {
            var data = new ProjectData
            {
                Objects =
                {
                    new ProjectObjectData
                    {
                        Name = "Loose",
                        Parametric = ParametricPrimitive.CreateBox(0.5f, 0.5f, 0.5f, 0f),
                        Mesh = null
                    }
                }
            };
            File.WriteAllText(path, System.Text.Json.JsonSerializer.Serialize(data));
            var roots = ProjectService.Load(path);
            Assert.Single(roots);
            Assert.NotNull(roots[0].SceneObject.MeshBlueprint);
            Assert.Equal(0.5f, roots[0].WorldBounds!.Value.Size.X, 3);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void DropToFloor_OnRotatedObject_UsesWorldBounds()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Tilted");
        cube.PositionY = 3f;
        cube.RotationZ = 45f; // rotated cube is taller: half height = sqrt(2)/2
        var bounds = cube.WorldBounds!.Value;
        // 1 m cube rotated 45° about Z: half diagonal ≈ 0.707 → lowest point ≈ 2.293.
        Assert.InRange(bounds.Min.Y, 2.2f, 2.4f);

        var manager = UndoRedoManager.Instance;
        var cmd = new TransformChangeCommand(cube.SceneObject,
            cube.SceneObject.Transform.Position,
            cube.LocalPositionForWorld(cube.WorldPosition + CadPlacement.FloorOffset(bounds)),
            cube.SceneObject.Transform.Rotation, cube.SceneObject.Transform.Rotation,
            cube.SceneObject.Transform.Scale, cube.SceneObject.Transform.Scale);
        manager.Execute(cmd);
        cube.Refresh();

        Assert.Equal(0f, cube.WorldBounds!.Value.Min.Y, 3);
        manager.Undo();
        cube.Refresh();
        Assert.Equal(3f, cube.PositionY, 4);
        manager.Clear();
    }
}
