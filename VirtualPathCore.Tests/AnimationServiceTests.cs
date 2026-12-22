using System.IO;
using System.Linq;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class AnimationServiceTests
{
    private static Quaternion<float> RotZ(float degrees)
        => Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitZ, degrees * MathF.PI / 180f);

    [Fact]
    public void ChannelKeyframes_AreTrackedIndependentlyPerProperty()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();

        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Position, 0, new Vector3D<float>(0, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Position, 2, new Vector3D<float>(4, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Rotation, 0, Vector3D<float>.Zero, Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Rotation, 4, Vector3D<float>.Zero, RotZ(90), Vector3D<float>.One);

        Assert.Equal(new[] { 0.0, 2.0 }, animation.GetChannelKeyframes(cube.SceneObject, AnimationChannel.Position));
        Assert.Equal(new[] { 0.0, 4.0 }, animation.GetChannelKeyframes(cube.SceneObject, AnimationChannel.Rotation));
        Assert.Empty(animation.GetChannelKeyframes(cube.SceneObject, AnimationChannel.Scale));

        animation.Seek(1);
        Assert.Equal(2f, cube.SceneObject.Transform.Position.X, 3);
        Assert.Equal(1f, cube.SceneObject.Transform.Scale.X, 3);
        var forward = Vector3D.Transform(Vector3D<float>.UnitY, cube.SceneObject.Transform.Rotation);
        // 22.5° around Z: Y rotates towards -X.
        Assert.Equal(-MathF.Sin(22.5f * MathF.PI / 180f), forward.X, 3);
        Assert.Equal(MathF.Cos(22.5f * MathF.PI / 180f), forward.Y, 3);
    }

    [Fact]
    public void AddingAChannelKeyAtAnExistingTime_PreservesOtherChannels()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 1, new Vector3D<float>(1, 2, 3), RotZ(30), new Vector3D<float>(2, 2, 2));

        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Position, 1, new Vector3D<float>(5, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);

        var frame = animation.GetKeyframes(cube.SceneObject).Single();
        Assert.Equal(5f, frame.Position.X, 3);
        Assert.True(frame.HasPosition);
        Assert.True(frame.HasRotation);
        Assert.True(frame.HasScale);
        Assert.Equal(2f, frame.Scale.X, 3);
        var rotatedUp = Vector3D.Transform(Vector3D<float>.UnitY, frame.Rotation);
        Assert.Equal(-MathF.Sin(MathF.PI / 6f), rotatedUp.X, 3);
        Assert.Equal(MathF.Cos(MathF.PI / 6f), rotatedUp.Y, 3);
    }

    [Fact]
    public void Easing_ChangesInterpolationCurve()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 0, new Vector3D<float>(0, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddKeyframe(cube.SceneObject, 2, new Vector3D<float>(10, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);

        animation.Seek(1);
        Assert.Equal(5f, cube.SceneObject.Transform.Position.X, 3);

        animation.SetKeyframeEasing(cube.SceneObject, 0, EasingMode.EaseIn);
        animation.Seek(1);
        Assert.Equal(2.5f, cube.SceneObject.Transform.Position.X, 3);

        animation.SetKeyframeEasing(cube.SceneObject, 0, EasingMode.EaseOut);
        animation.Seek(1);
        Assert.Equal(7.5f, cube.SceneObject.Transform.Position.X, 3);

        animation.SetKeyframeEasing(cube.SceneObject, 0, EasingMode.EaseInOut);
        animation.Seek(1);
        Assert.Equal(5f, cube.SceneObject.Transform.Position.X, 3);

        animation.SetKeyframeEasing(cube.SceneObject, 0, EasingMode.Step);
        animation.Seek(1.999);
        Assert.Equal(0f, cube.SceneObject.Transform.Position.X, 3);
        animation.Seek(2);
        Assert.Equal(10f, cube.SceneObject.Transform.Position.X, 3);
    }

    [Theory]
    [InlineData(EasingMode.Linear, 0.5f, 0.5f)]
    [InlineData(EasingMode.EaseIn, 0.5f, 0.25f)]
    [InlineData(EasingMode.EaseOut, 0.5f, 0.75f)]
    [InlineData(EasingMode.EaseInOut, 0.5f, 0.5f)]
    [InlineData(EasingMode.EaseInOut, 0.25f, 0.15625f)]
    [InlineData(EasingMode.Step, 0.9f, 0f)]
    public void ApplyEasing_ReturnsExpectedCurveValues(EasingMode mode, float t, float expected)
    {
        Assert.Equal(expected, AnimationService.ApplyEasing(mode, t), 4);
    }

    [Fact]
    public void MoveKeyframe_RetimesClampsAndRecomputesMaxTime()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 0, new Vector3D<float>(0, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddKeyframe(cube.SceneObject, 2, new Vector3D<float>(2, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);

        Assert.True(animation.MoveKeyframe(cube.SceneObject, 0, 1));
        Assert.Equal(new[] { 1.0, 2.0 }, animation.GetKeyframes(cube.SceneObject).Select(k => k.Time).ToArray());
        Assert.Equal(2.0, animation.MaxTime, 3);

        Assert.True(animation.MoveKeyframe(cube.SceneObject, 2, 1));
        var merged = animation.GetKeyframes(cube.SceneObject).Single();
        Assert.Equal(1.0, merged.Time, 3);
        Assert.Equal(2f, merged.Position.X, 3);
        Assert.Equal(1.0, animation.MaxTime, 3);

        Assert.True(animation.MoveKeyframe(cube.SceneObject, 1, -5));
        Assert.Equal(0.0, animation.GetKeyframes(cube.SceneObject).Single().Time, 3);
        Assert.False(animation.MoveKeyframe(cube.SceneObject, 99, 3));
    }

    [Fact]
    public void MoveKeyframe_MergesMovedChannelsIntoExistingTarget()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 0, new Vector3D<float>(1, 1, 1), RotZ(45), new Vector3D<float>(2, 2, 2));
        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Position, 2, new Vector3D<float>(9, 9, 9), Quaternion<float>.Identity, Vector3D<float>.One);

        Assert.True(animation.MoveKeyframe(cube.SceneObject, 2, 0));

        var frame = animation.GetKeyframes(cube.SceneObject).Single();
        Assert.Equal(9f, frame.Position.X, 3);
        Assert.True(frame.HasPosition);
        Assert.True(frame.HasRotation);
        Assert.True(frame.HasScale);
        Assert.Equal(2f, frame.Scale.X, 3);
        var rotatedUp = Vector3D.Transform(Vector3D<float>.UnitY, frame.Rotation);
        Assert.Equal(-MathF.Sqrt(0.5f), rotatedUp.X, 3);
        Assert.Equal(MathF.Sqrt(0.5f), rotatedUp.Y, 3);
    }

    [Fact]
    public void RemoveAndClearKeyframes_RecomputeMaxTime()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 1, Vector3D<float>.Zero, Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddKeyframe(cube.SceneObject, 5, Vector3D<float>.Zero, Quaternion<float>.Identity, Vector3D<float>.One);

        animation.RemoveKeyframe(cube.SceneObject, 5);
        Assert.Equal(1.0, animation.MaxTime, 3);

        animation.ClearKeyframes(cube.SceneObject);
        Assert.Equal(0.0, animation.MaxTime, 3);
        Assert.Empty(animation.GetKeyframes(cube.SceneObject));
    }

    [Fact]
    public void SceneService_FlagsAnimatedObjectsAndTheirDescendants()
    {
        var scene = new SceneService();
        var parent = scene.AddCube("Parent");
        var child = SceneObjectViewModel.CreateCube("Child");
        parent.AddChildViewModel(child);
        scene.SubscribeTo(parent);
        var other = scene.AddCube("Other");

        var animation = new AnimationService();
        animation.AddChannelKeyframe(parent.SceneObject, AnimationChannel.Position, 0, Vector3D<float>.Zero, Quaternion<float>.Identity, Vector3D<float>.One);
        animation.AddChannelKeyframe(parent.SceneObject, AnimationChannel.Position, 1, new Vector3D<float>(1, 0, 0), Quaternion<float>.Identity, Vector3D<float>.One);
        scene.Animation = animation;

        Assert.True(scene.IsAnimatedOrDescendant(parent.SceneObject));
        Assert.True(scene.IsAnimatedOrDescendant(child.SceneObject));
        Assert.False(scene.IsAnimatedOrDescendant(other.SceneObject));

        scene.Animation = null;
        Assert.False(scene.IsAnimatedOrDescendant(child.SceneObject));
    }

    [Fact]
    public void Project_RoundTripsChannelsAndEasing()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Animated");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 0.5, new Vector3D<float>(1, 2, 3), Quaternion<float>.Identity, Vector3D<float>.One, EasingMode.EaseInOut);
        animation.AddChannelKeyframe(cube.SceneObject, AnimationChannel.Position, 1.5, new Vector3D<float>(4, 5, 6), Quaternion<float>.Identity, Vector3D<float>.One, EasingMode.Step);
        scene.Animation = animation;

        string path = Path.Combine(Path.GetTempPath(), $"vp-anim-ch-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects, animation);
            var loaded = ProjectService.LoadWithKeyframes(path);
            Assert.Equal(2, loaded.Keyframes.Count);

            var unified = loaded.Keyframes.Single(k => Math.Abs(k.Time - 0.5) < 1e-6);
            Assert.Equal("EaseInOut", unified.Easing);
            Assert.Equal(3, unified.Channels!.Length);
            Assert.Contains("Position", unified.Channels);
            Assert.Contains("Rotation", unified.Channels);
            Assert.Contains("Scale", unified.Channels);

            var positionOnly = loaded.Keyframes.Single(k => Math.Abs(k.Time - 1.5) < 1e-6);
            Assert.Equal("Step", positionOnly.Easing);
            Assert.Equal(new[] { "Position" }, positionOnly.Channels);
            Assert.Equal(4f, positionOnly.Position[0], 3);

            // Legacy keyframes without Channels / Easing fields must still deserialize.
            string json = File.ReadAllText(path);
            using var doc = JsonDocument.Parse(json);
            var legacyJson = JsonSerializer.Serialize(new ProjectData
            {
                Objects = new(),
                Keyframes = new() { new ProjectKeyframeData { ObjectPath = "0", Time = 1, Channels = null, Easing = null } }
            });
            var legacy = JsonSerializer.Deserialize<ProjectData>(legacyJson)!;
            Assert.Null(legacy.Keyframes[0].Channels);
            Assert.Null(legacy.Keyframes[0].Easing);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
