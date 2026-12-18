using System;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo.Commands;
using Xunit;

namespace VirtualPathCore.Tests;

public class EditorInteractionTests
{
    private static Camera FrontCamera()
    {
        var cam = new Camera
        {
            Position = new Vector3D<float>(0, 0, 3),
            Width = 100,
            Height = 100,
            Fov = 45f
        };
        return cam;
    }

    [Fact]
    public void Picking_CenterRayHitsCube_AndCornerMisses()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var cam = FrontCamera();

        var hit = PickingService.Pick(scene, cam, 100, 100, 50, 50);
        Assert.NotNull(hit);
        Assert.Same(cube, hit!.Value.Object);
        Assert.InRange(hit.Value.Distance, 2.0f, 3.0f);

        var miss = PickingService.Pick(scene, cam, 100, 100, 2, 2);
        Assert.Null(miss);
    }

    [Fact]
    public void Picking_PrefersNearestObject_AndSkipsInactive()
    {
        var scene = new SceneService();
        var far = scene.AddCube("Far");
        var near = scene.AddCube("Near");
        near.PositionZ = 1f;
        var cam = FrontCamera();

        var hit = PickingService.Pick(scene, cam, 100, 100, 50, 50);
        Assert.NotNull(hit);
        Assert.Same(near, hit!.Value.Object);

        near.IsVisible = false;
        var hit2 = PickingService.Pick(scene, cam, 100, 100, 50, 50);
        Assert.NotNull(hit2);
        Assert.Same(far, hit2!.Value.Object);
    }

    [Fact]
    public void Project_WorldOrigin_MapsToViewportCenter()
    {
        var cam = FrontCamera();
        var p = PickingService.Project(Vector3D<float>.Zero, cam, 100, 100);
        Assert.NotNull(p);
        Assert.InRange(p!.Value.X, 49.5f, 50.5f);
        Assert.InRange(p.Value.Y, 49.5f, 50.5f);
    }

    [Fact]
    public void Animation_SeekInterpolates_AndRemoveKeyframeWorks()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 0, new Vector3D<float>(0, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddKeyframe(cube.SceneObject, 2, new Vector3D<float>(4, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);

        animation.Seek(1);
        Assert.InRange(cube.PositionX, 1.99f, 2.01f);
        Assert.Equal(2, animation.GetKeyframes(cube.SceneObject).Count);

        animation.RemoveKeyframe(cube.SceneObject, 0);
        Assert.Single(animation.GetKeyframes(cube.SceneObject));
        Assert.Equal(2, animation.MaxTime);
    }

    [Fact]
    public void ReplaceSceneCommand_UndoAndRedoRestoreSnapshots()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        var before = scene.SceneObjects.ToList();

        scene.Clear();
        scene.AddCube("B");
        var after = scene.SceneObjects.ToList();

        var command = new ReplaceSceneCommand(scene, "Replace", before, after);
        command.Undo();
        Assert.Single(scene.SceneObjects);
        Assert.Equal("A", scene.SceneObjects[0].Name);

        command.Execute();
        Assert.Single(scene.SceneObjects);
        Assert.Equal("B", scene.SceneObjects[0].Name);
    }
}
