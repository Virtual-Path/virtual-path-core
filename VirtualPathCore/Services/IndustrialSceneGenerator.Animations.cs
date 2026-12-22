using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public static partial class IndustrialSceneGenerator
{
    private const double InspectionLinePresetDuration = 10.0;
    private const double PalletizingPresetDuration = 10.0;
    private const double CloseUpPresetDuration = 8.0;
    private const double ConveyorWrapHold = 0.02;

    /// <summary>
    /// Build the looping preset animation for the generated scene type and attach it to the
    /// scene. Every track is closed (the pose at t = duration matches t = 0) so editor
    /// playback and CameraBridge's live stream loop seamlessly.
    /// </summary>
    private static void ApplyPresetAnimation(SceneService scene, IndustrialSceneType type)
    {
        var animation = new AnimationService();
        var lookup = IndexSceneObjects(scene);
        switch (type)
        {
            case IndustrialSceneType.InspectionLine:
                BuildInspectionLineAnimation(animation, lookup);
                break;
            case IndustrialSceneType.BinPicking:
                BuildBinPickingAnimation(animation, lookup);
                break;
            case IndustrialSceneType.Palletizing:
                BuildPalletizingAnimation(animation, lookup);
                break;
            case IndustrialSceneType.Assembly:
                BuildAssemblyAnimation(animation, lookup);
                break;
            case IndustrialSceneType.Measurement:
                BuildMeasurementAnimation(animation, lookup);
                break;
            case IndustrialSceneType.SurfaceDefect:
                BuildSurfaceDefectAnimation(animation, lookup);
                break;
        }

        if (animation.Keyframes.Count == 0)
            return;

        animation.Seek(0);
        scene.Animation = animation;
    }

    private static Dictionary<string, SceneObjectViewModel> IndexSceneObjects(SceneService scene)
    {
        var map = new Dictionary<string, SceneObjectViewModel>(StringComparer.Ordinal);
        void Walk(SceneObjectViewModel vm)
        {
            map[vm.Name] = vm;
            foreach (var child in vm.Children)
                Walk(child);
        }
        foreach (var root in scene.SceneObjects)
            Walk(root);
        return map;
    }

    private static SceneObjectViewModel? Find(Dictionary<string, SceneObjectViewModel> lookup, string name)
        => lookup.TryGetValue(name, out var vm) ? vm : null;

    private static void AddPositionTrack(AnimationService animation, SceneObjectViewModel vm,
        params (double Time, Vector3D<float> Position, EasingMode Easing)[] keys)
    {
        var transform = vm.SceneObject.Transform;
        foreach (var key in keys)
            animation.AddChannelKeyframe(vm.SceneObject, AnimationChannel.Position, key.Time,
                key.Position, transform.Rotation, transform.Scale, key.Easing);
    }

    private static void AddRotationTrack(AnimationService animation, SceneObjectViewModel vm,
        params (double Time, Quaternion<float> Rotation, EasingMode Easing)[] keys)
    {
        var transform = vm.SceneObject.Transform;
        foreach (var key in keys)
            animation.AddChannelKeyframe(vm.SceneObject, AnimationChannel.Rotation, key.Time,
                transform.Position, key.Rotation, transform.Scale, key.Easing);
    }

    /// <summary>World-space yaw applied after the object's current orientation.</summary>
    private static Quaternion<float> WorldYaw(Quaternion<float> rotation, float degrees)
        => Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitY, degrees * (MathF.PI / 180f)) * rotation;

    /// <summary>Rotation around the object's own local axis.</summary>
    private static Quaternion<float> LocalRotation(Quaternion<float> rotation, Vector3D<float> axis, float degrees)
        => rotation * Quaternion<float>.CreateFromAxisAngle(axis, degrees * (MathF.PI / 180f));

    /// <summary>
    /// Loop a workpiece along a conveyor from +X to -X. At the belt end the object is held
    /// for <see cref="ConveyorWrapHold"/> seconds with a Step key and then re-enters at the
    /// opposite end; the final key equals the initial pose so the cycle wraps without a jump.
    /// </summary>
    private static void AddConveyorLoop(AnimationService animation, SceneObjectViewModel vm,
        float minX, float maxX, double duration)
    {
        var transform = vm.SceneObject.Transform;
        var p = transform.Position;
        float length = maxX - minX;
        if (length <= 0f || duration <= ConveyorWrapHold * 4)
            return;

        double speed = length / duration;
        double exitTime = (p.X - minX) / speed;
        double entryTime = exitTime + ConveyorWrapHold;
        if (exitTime <= ConveyorWrapHold || entryTime >= duration - ConveyorWrapHold)
            return;

        float entryX = maxX - (float)(speed * ConveyorWrapHold);
        AddPositionTrack(animation, vm,
            (0.0, new Vector3D<float>(p.X, p.Y, p.Z), EasingMode.Linear),
            (exitTime, new Vector3D<float>(minX, p.Y, p.Z), EasingMode.Step),
            (entryTime, new Vector3D<float>(entryX, p.Y, p.Z), EasingMode.Linear),
            (duration, new Vector3D<float>(p.X, p.Y, p.Z), EasingMode.Linear));
    }

    private static readonly string[] RobotSweepParts =
    {
        "Robot_Arm", "Robot_Joints", "Robot_Tool", "Robot_Cable"
    };

    private static void AddRobotSweep(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup,
        double duration, float amplitudeDegrees)
    {
        foreach (var name in RobotSweepParts)
        {
            var vm = Find(lookup, name);
            if (vm == null) continue;
            var rotation = vm.SceneObject.Transform.Rotation;
            AddRotationTrack(animation, vm,
                (0.0, rotation, EasingMode.EaseInOut),
                (duration * 0.25, WorldYaw(rotation, amplitudeDegrees), EasingMode.EaseInOut),
                (duration * 0.75, WorldYaw(rotation, -amplitudeDegrees), EasingMode.EaseInOut),
                (duration, rotation, EasingMode.EaseInOut));
        }
    }

    // ---------- per-scene preset animations ----------

    private static void BuildInspectionLineAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = InspectionLinePresetDuration;
        foreach (var vm in lookup.Values.Where(v => v.Parent == null && v.Name.StartsWith("WP_", StringComparison.Ordinal)))
            AddConveyorLoop(animation, vm, -3.45f, 3.45f, duration);
        AddRobotSweep(animation, lookup, duration, 12f);
    }

    private static void BuildBinPickingAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = CloseUpPresetDuration;
        AddRobotSweep(animation, lookup, duration, 10f);

        var part = Find(lookup, "Part_Defect_MissingHole")
            ?? lookup.Values.FirstOrDefault(v => v.Parent == null
                && v.Name.StartsWith("Part_", StringComparison.Ordinal)
                && !v.Name.StartsWith("Part_Defect", StringComparison.Ordinal));
        if (part == null)
            return;

        var transform = part.SceneObject.Transform;
        var p = transform.Position;
        var q = transform.Rotation;
        const float lift = 0.36f;
        var lifted = new Vector3D<float>(p.X, p.Y + lift, p.Z);
        AddPositionTrack(animation, part,
            (0.0, p, EasingMode.EaseInOut),
            (1.0, lifted, EasingMode.EaseInOut),
            (5.0, lifted, EasingMode.EaseInOut),
            (6.5, p, EasingMode.EaseInOut),
            (duration, p, EasingMode.Linear));
        AddRotationTrack(animation, part,
            (0.0, q, EasingMode.Linear),
            (1.0, q, EasingMode.Linear),
            (2.0, LocalRotation(q, Vector3D<float>.UnitY, 120f), EasingMode.Linear),
            (3.0, LocalRotation(q, Vector3D<float>.UnitY, 240f), EasingMode.Linear),
            (4.0, LocalRotation(q, Vector3D<float>.UnitY, 360f), EasingMode.Linear),
            (5.0, LocalRotation(q, Vector3D<float>.UnitY, 360f), EasingMode.Linear));
    }

    private static void BuildPalletizingAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = PalletizingPresetDuration;
        foreach (var name in new[] { "Carton_Infeed_0", "Carton_Infeed_1" })
        {
            var vm = Find(lookup, name);
            if (vm != null)
                AddConveyorLoop(animation, vm, -2.05f, 2.05f, duration);
        }
        AddRobotSweep(animation, lookup, duration, 10f);
    }

    private static void BuildAssemblyAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = CloseUpPresetDuration;
        const float lift = 0.07f;
        foreach (var name in new[] { "Assembly_Plate", "Assembly_Bracket", "Assembly_Boss" })
        {
            var vm = Find(lookup, name);
            if (vm == null) continue;
            var p = vm.SceneObject.Transform.Position;
            var lifted = new Vector3D<float>(p.X, p.Y + lift, p.Z);
            AddPositionTrack(animation, vm,
                (0.0, p, EasingMode.EaseInOut),
                (1.2, lifted, EasingMode.EaseInOut),
                (3.0, lifted, EasingMode.EaseInOut),
                (4.2, p, EasingMode.EaseInOut),
                (duration, p, EasingMode.EaseInOut));
        }

        foreach (var name in new[] { "Assembly_Clamp_0_Handle", "Assembly_Clamp_1_Handle" })
        {
            var vm = Find(lookup, name);
            if (vm == null) continue;
            var rotation = vm.SceneObject.Transform.Rotation;
            var open = LocalRotation(rotation, Vector3D<float>.UnitX, -22f);
            AddRotationTrack(animation, vm,
                (0.0, rotation, EasingMode.EaseInOut),
                (1.2, open, EasingMode.EaseInOut),
                (3.0, open, EasingMode.EaseInOut),
                (4.2, rotation, EasingMode.EaseInOut),
                (duration, rotation, EasingMode.EaseInOut));
        }
    }

    private static void BuildMeasurementAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = CloseUpPresetDuration;
        var needle = Find(lookup, "Gauge_DialNeedle");
        if (needle != null)
        {
            var rotation = needle.SceneObject.Transform.Rotation;
            var swept = LocalRotation(rotation, Vector3D<float>.UnitZ, 60f);
            AddRotationTrack(animation, needle,
                (0.0, rotation, EasingMode.EaseInOut),
                (duration * 0.5, swept, EasingMode.EaseInOut),
                (duration, rotation, EasingMode.EaseInOut));
        }

        var slot = Find(lookup, "Gauge_SlotBlock");
        if (slot != null)
        {
            var rotation = slot.SceneObject.Transform.Rotation;
            var turned = LocalRotation(rotation, Vector3D<float>.UnitY, 18f);
            AddRotationTrack(animation, slot,
                (0.0, rotation, EasingMode.EaseInOut),
                (duration * 0.5, turned, EasingMode.EaseInOut),
                (duration, rotation, EasingMode.EaseInOut));
        }
    }

    private static void BuildSurfaceDefectAnimation(AnimationService animation, Dictionary<string, SceneObjectViewModel> lookup)
    {
        const double duration = CloseUpPresetDuration;
        const float sweep = 0.34f;
        foreach (var name in new[] { "Inspection_LightBar_Housing", "Inspection_LightBar_Emitter" })
        {
            var vm = Find(lookup, name);
            if (vm == null) continue;
            var p = vm.SceneObject.Transform.Position;
            AddPositionTrack(animation, vm,
                (0.0, p, EasingMode.EaseInOut),
                (duration * 0.25, new Vector3D<float>(p.X + sweep, p.Y, p.Z), EasingMode.EaseInOut),
                (duration * 0.75, new Vector3D<float>(p.X - sweep, p.Y, p.Z), EasingMode.EaseInOut),
                (duration, p, EasingMode.EaseInOut));
        }
    }
}
