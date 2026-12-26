using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class PlcSimulationSceneTests
{
    private static (SceneService Service, PlcSimulationScene Scene, PlcPlaybackEngine Engine) BuildCylinderCell()
    {
        var service = new SceneService();
        var document = PlcTestData.ClosedLoopCylinderDocument();
        var result = PlcTestData.ClosedLoopCylinderResult();
        var scene = new PlcSimulationScene(service);
        scene.Build(document, result);
        return (service, scene, new PlcPlaybackEngine(document, result));
    }

    private static PlcPlaybackFrame Frame(double timeMs, params (string Kind, string Id, string State, bool Bit)[] overrides)
    {
        var bits = new Dictionary<string, bool>();
        var devices = new List<PlcDeviceFrame>();
        foreach (var item in overrides)
        {
            if (item.Kind == "PLANT")
                devices.Add(new PlcDeviceFrame { DeviceId = item.Id, Kind = "", State = item.State });
            else
                bits[item.Id] = item.Bit;
        }
        return new PlcPlaybackFrame { TimeMs = timeMs, ScanIndex = 0, Bits = bits, Devices = devices };
    }

    [Fact]
    public void Build_CreatesBenchDevicesOutputCabinetAndCameraPose()
    {
        var (service, scene, _) = BuildCylinderCell();

        Assert.True(scene.IsBuilt);
        Assert.Equal(1, scene.CylinderCount);
        Assert.Equal(1, scene.VisionCount);
        Assert.Equal(0, scene.ConveyorCount);
        Assert.Equal(6, scene.LampCount);
        Assert.Equal(new[] { "Q0.0", "Q0.1", "Q0.2", "Q0.3", "Q0.4", "Q0.5" }, scene.OutputAddresses.ToArray());
        Assert.Equal(scene.TotalObjectCount, service.SceneObjects.Count);
        Assert.NotNull(scene.FindObject("bench"));
        Assert.NotNull(scene.FindObject("cabinet"));
        Assert.NotNull(scene.FindObject("cylinder-rod", "cyl1"));
        Assert.NotNull(scene.FindObject("vision-camera", "cam1"));
        Assert.NotNull(scene.FindObject("vision-beam", "cam1"));
        Assert.NotNull(scene.FindOutputLamp("Q0.3"));
        Assert.Null(scene.FindOutputLamp("Q9.9"));
        Assert.NotNull(scene.FindCylinderRod("cyl1"));
        Assert.Equal("1", scene.FindCylinderRod("cyl1")!.SceneObject.GetCustomProperty<string>(PlcSimulationScene.DynamicTransformMarker));
        Assert.Equal("cyl1", scene.FindCylinderPusher("cyl1")!.SceneObject.GetCustomProperty<string>(PlcSimulationScene.PlcDeviceIdProperty));

        Assert.True(scene.CameraPose.Distance >= 4f);
        Assert.Equal(-20f, scene.CameraPose.PitchDegrees);
        Assert.Equal(-145f, scene.CameraPose.YawDegrees);
        Assert.True(scene.CameraPose.Target.Y > 0f);
    }

    [Fact]
    public void ApplyFrame_AnimatesCylinderRodSensorsVisionBeaconBeamAndOutputLamps()
    {
        var (service, scene, engine) = BuildCylinderCell();
        SceneObjectViewModel rod = scene.FindCylinderRod("cyl1")!;
        SceneObjectViewModel pusher = scene.FindCylinderPusher("cyl1")!;
        SceneObjectViewModel retractedSensor = scene.FindObject("sensor-retracted", "cyl1")!;
        SceneObjectViewModel extendedSensor = scene.FindObject("sensor-extended", "cyl1")!;
        SceneObjectViewModel beam = scene.FindObject("vision-beam", "cam1")!;
        SceneObjectViewModel beacon = scene.FindObject("vision-beacon", "cam1")!;
        SceneObjectViewModel part = scene.FindObject("vision-part", "cam1")!;
        SceneObjectViewModel q03Lamp = scene.FindOutputLamp("Q0.3")!;

        float expectedRodRetractedX = rod.SceneObject.Transform.Position.X;
        float expectedPusherRetractedX = pusher.SceneObject.Transform.Position.X;

        scene.ApplyFrame(engine.FrameAt(0));
        Assert.True(retractedSensor.SceneObject.Material!.EmissiveIntensity > 1f);
        Assert.Equal(PlcSimulationScene.SensorOn, retractedSensor.SceneObject.Material!.Albedo);
        Assert.Equal(0f, extendedSensor.SceneObject.Material!.EmissiveIntensity);
        Assert.False(beam.SceneObject.Active);
        Assert.Equal(PlcSimulationScene.BeaconIdle, beacon.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.PartNeutral, part.SceneObject.Material!.Albedo);
        Assert.Equal(0f, q03Lamp.SceneObject.Material!.EmissiveIntensity);

        // t = 205 sits halfway through the 110..300 ms extend stroke.
        scene.ApplyFrame(engine.FrameAt(205.0));
        float pos = engine.FrameAt(205.0).Device("cyl1")!.Position;
        Assert.InRange(pos, 0.45f, 0.55f);
        Assert.Equal(expectedRodRetractedX + pos * PlcSimulationScene.CylinderTravel,
            rod.SceneObject.Transform.Position.X, 3);
        Assert.Equal(expectedPusherRetractedX + pos * PlcSimulationScene.CylinderTravel,
            pusher.SceneObject.Transform.Position.X, 3);
        Assert.Equal(0f, retractedSensor.SceneObject.Material!.EmissiveIntensity);
        Assert.Equal(0f, extendedSensor.SceneObject.Material!.EmissiveIntensity);

        scene.ApplyFrame(engine.FrameAt(310));
        Assert.True(extendedSensor.SceneObject.Material!.EmissiveIntensity > 1f);
        Assert.Equal(PlcSimulationScene.SensorOn, extendedSensor.SceneObject.Material!.Albedo);
        Assert.True(beam.SceneObject.Active);
        Assert.Equal(PlcSimulationScene.BeaconBusy, beacon.SceneObject.Material!.Albedo);
        Assert.True(beacon.SceneObject.Material!.EmissiveIntensity > 1f);
        Assert.Equal(PlcSimulationScene.PartBusy, part.SceneObject.Material!.Albedo);
        Assert.Equal(expectedRodRetractedX + PlcSimulationScene.CylinderTravel,
            rod.SceneObject.Transform.Position.X, 3);

        scene.ApplyFrame(engine.FrameAt(510));
        Assert.False(beam.SceneObject.Active);
        Assert.Equal(PlcSimulationScene.BeaconPass, beacon.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.PartPass, part.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.LampOn, q03Lamp.SceneObject.Material!.Albedo);
        Assert.True(q03Lamp.SceneObject.Material!.EmissiveIntensity > 1f);
        Assert.Equal(PlcSimulationScene.LampOff, scene.FindOutputLamp("Q0.4")!.SceneObject.Material!.Albedo);

        scene.ApplyFrame(engine.FrameAt(615));
        Assert.Equal("RETRACTING", engine.FrameAt(615).Device("cyl1")!.State);
        Assert.InRange(rod.SceneObject.Transform.Position.X,
            expectedRodRetractedX + 0.01f, expectedRodRetractedX + PlcSimulationScene.CylinderTravel - 0.01f);

        scene.ApplyFrame(engine.FrameAt(710));
        Assert.Equal(expectedRodRetractedX, rod.SceneObject.Transform.Position.X, 3);
        Assert.Equal(expectedPusherRetractedX, pusher.SceneObject.Transform.Position.X, 3);
        Assert.Equal(PlcSimulationScene.BeaconIdle, beacon.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.PartNeutral, part.SceneObject.Material!.Albedo);
        Assert.Equal(0f, q03Lamp.SceneObject.Material!.EmissiveIntensity);
        Assert.True(retractedSensor.SceneObject.Material!.EmissiveIntensity > 1f);
    }

    [Fact]
    public void ApplyFrame_NgResultRecoloursBeaconPartAndRejectLamp()
    {
        var (_, scene, _) = BuildCylinderCell();
        PlcPlaybackFrame ngFrame = Frame(510,
            ("PLANT", "cyl1", "EXTENDED", false), ("PLANT", "cam1", "NG", false),
            ("BIT", "M20.2", "", true), ("BIT", "Q0.4", "", true), ("BIT", "Q0.3", "", false),
            ("BIT", "I0.2", "", true));

        scene.ApplyFrame(ngFrame);

        SceneObjectViewModel beacon = scene.FindObject("vision-beacon", "cam1")!;
        SceneObjectViewModel part = scene.FindObject("vision-part", "cam1")!;
        Assert.Equal(PlcSimulationScene.BeaconNg, beacon.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.PartNg, part.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.LampOn, scene.FindOutputLamp("Q0.4")!.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.LampOff, scene.FindOutputLamp("Q0.3")!.SceneObject.Material!.Albedo);
        Assert.False(scene.FindObject("vision-beam", "cam1")!.SceneObject.Active);
    }

    [Fact]
    public void Build_ReplacesPreviousSceneWithoutLeavingDuplicateObjects()
    {
        var (service, scene, _) = BuildCylinderCell();
        int firstCount = scene.TotalObjectCount;
        Assert.Equal(firstCount, service.SceneObjects.Count);

        scene.Build(PlcTestData.ClosedLoopCylinderDocument(), PlcTestData.ClosedLoopCylinderResult());
        Assert.Equal(firstCount, scene.TotalObjectCount);
        Assert.Equal(firstCount, service.SceneObjects.Count);
        Assert.Equal(1, scene.CylinderCount);

        scene.Clear();
        Assert.False(scene.IsBuilt);
        Assert.Empty(service.SceneObjects);
        Assert.Equal(0, scene.TotalObjectCount);
        Assert.Equal(0, scene.LampCount);
    }

    [Fact]
    public void ConveyorScene_ShowsMovingPartsOnlyWhileRunning()
    {
        var service = new SceneService();
        var scene = new PlcSimulationScene(service);
        var document = PlcTestData.ConveyorDocument();
        scene.Build(document, PlcTestData.ConveyorResult());
        var engine = new PlcPlaybackEngine(document, PlcTestData.ConveyorResult());

        Assert.Equal(1, scene.ConveyorCount);
        Assert.Equal(2, scene.LampCount);
        SceneObjectViewModel[] parts = service.SceneObjects
            .Where(vm => vm.SceneObject.GetCustomProperty<string>(PlcSimulationScene.PlcRoleProperty) == "conveyor-part")
            .ToArray();
        Assert.Equal(PlcSimulationScene.ConveyorPartCount, parts.Length);
        SceneObjectViewModel indicator = scene.FindObject("conveyor-lamp", "conv1")!;
        Assert.Equal(SurfaceDetail.Cardboard, parts[0].SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.Rubber, scene.FindObject("conveyor-belt", "conv1")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.BrushedMetal, scene.FindObject("conveyor-frame", "conv1")!.SceneObject.Material!.Detail);
        Assert.NotNull(scene.FindObject("conveyor-motor", "conv1"));
        Assert.NotNull(scene.FindObject("conveyor-cable", "conv1"));
        SceneObjectViewModel[] tapes = service.SceneObjects
            .Where(vm => vm.SceneObject.GetCustomProperty<string>(PlcSimulationScene.PlcRoleProperty) == "conveyor-tape")
            .ToArray();
        Assert.Equal(PlcSimulationScene.ConveyorPartCount, tapes.Length);
        Assert.All(tapes, tape => Assert.False(tape.SceneObject.Active));

        scene.ApplyFrame(engine.FrameAt(0));
        Assert.All(parts, part => Assert.False(part.SceneObject.Active));
        Assert.Equal(0f, indicator.SceneObject.Material!.EmissiveIntensity);

        scene.ApplyFrame(engine.FrameAt(100));
        Assert.All(parts, part => Assert.True(part.SceneObject.Active));
        Assert.All(tapes, tape => Assert.True(tape.SceneObject.Active));
        Assert.Equal(parts[0].SceneObject.Transform.Position.X, tapes[0].SceneObject.Transform.Position.X, 3);
        Assert.Equal(PlcSimulationScene.ConveyorPartY + 0.102f, tapes[0].SceneObject.Transform.Position.Y, 3);
        Assert.Equal(PlcSimulationScene.RunIndicatorOn, indicator.SceneObject.Material!.Albedo);
        // runElapsed = 100 - 60 = 40 ms, spacing 200 ms: phases 0.2 and 0.7 along a 2.7 m belt.
        float slotX = parts[0].SceneObject.Transform.Position.X - (PlcSimulationScene.ConveyorStartX + 0.2f * (PlcSimulationScene.ConveyorEndX - PlcSimulationScene.ConveyorStartX));
        Assert.Equal(slotX + PlcSimulationScene.ConveyorStartX + 0.2f * (PlcSimulationScene.ConveyorEndX - PlcSimulationScene.ConveyorStartX),
            parts[0].SceneObject.Transform.Position.X, 3);
        Assert.Equal(slotX + PlcSimulationScene.ConveyorStartX + 0.7f * (PlcSimulationScene.ConveyorEndX - PlcSimulationScene.ConveyorStartX),
            parts[1].SceneObject.Transform.Position.X, 3);
        Assert.Equal(PlcSimulationScene.ConveyorPartY, parts[0].SceneObject.Transform.Position.Y, 3);
        Assert.Equal(PlcSimulationScene.LampOn, scene.FindOutputLamp("Q0.0")!.SceneObject.Material!.Albedo);

        float xBefore = parts[0].SceneObject.Transform.Position.X;
        scene.ApplyFrame(engine.FrameAt(120));
        Assert.True(parts[0].SceneObject.Transform.Position.X > xBefore);

        scene.ApplyFrame(engine.FrameAt(460));
        Assert.All(parts, part => Assert.False(part.SceneObject.Active));
        Assert.All(tapes, tape => Assert.False(tape.SceneObject.Active));
        Assert.Equal(0f, indicator.SceneObject.Material!.EmissiveIntensity);
        Assert.Equal(PlcSimulationScene.LampOff, scene.FindOutputLamp("Q0.0")!.SceneObject.Material!.Albedo);
        Assert.Equal(PlcSimulationScene.LampOn, scene.FindOutputLamp("Q0.1")!.SceneObject.Material!.Albedo);
    }

    [Fact]
    public void ScenarioWithoutPlant_StillBuildsBenchAndOutputLamps()
    {
        var service = new SceneService();
        var scene = new PlcSimulationScene(service);
        var document = new PlcScenarioDocument("1.0", "open-loop", null, 100, 10,
            new PlcProgramDocument("p", null, new List<PlcRungDocument> { new("r1", null) }), null, null);
        var result = new PlcRunResult("1.0", "open-loop", 100, 10, 11,
            new Dictionary<string, bool> { ["Q0.0"] = false }, new Dictionary<string, bool>(),
            new Dictionary<string, bool>(), new List<PlcTimerState>(), new List<PlcCounterState>(),
            new List<PlcOutputStats>(), new List<PlcPlantStat>(), null, new List<PlcTraceEvent>());

        scene.Build(document, result);
        Assert.True(scene.IsBuilt);
        Assert.Equal(0, scene.CylinderCount);
        Assert.Equal(0, scene.VisionCount);
        Assert.Equal(0, scene.ConveyorCount);
        Assert.Equal(1, scene.LampCount);
        Assert.NotNull(scene.FindObject("bench"));

        // Applying a frame before building is a safe no-op.
        var fresh = new PlcSimulationScene(service);
        fresh.ApplyFrame(new PlcPlaybackFrame());
        Assert.False(fresh.IsBuilt);
    }

    [Fact]
    public void RefinedModels_UseDetailedMeshesProceduralMaterialsAndStudioLighting()
    {
        var (service, scene, _) = BuildCylinderCell();

        // Every device is assembled from several material groups (chamfered base, brushed barrel/hardware,
        // brass fittings, PU hoses, sensor bodies, cable + LEDs) on a framed workbench and epoxy floor.
        Assert.NotNull(scene.FindObject("floor"));
        Assert.NotNull(scene.FindObject("bench-frame"));
        Assert.NotNull(scene.FindObject("bench-feet"));
        Assert.NotNull(scene.FindObject("cylinder-base", "cyl1"));
        Assert.NotNull(scene.FindObject("cylinder-barrel", "cyl1"));
        Assert.NotNull(scene.FindObject("cylinder-hardware", "cyl1"));
        Assert.NotNull(scene.FindObject("cylinder-fittings", "cyl1"));
        Assert.NotNull(scene.FindObject("cylinder-hoses", "cyl1"));
        Assert.NotNull(scene.FindObject("cylinder-sensor-bodies", "cyl1"));
        Assert.NotNull(scene.FindObject("vision-post", "cam1"));
        Assert.NotNull(scene.FindObject("vision-ring", "cam1"));
        Assert.NotNull(scene.FindObject("vision-lens", "cam1"));
        Assert.NotNull(scene.FindObject("vision-cable", "cam1"));
        Assert.NotNull(scene.FindObject("cabinet-hardware"));
        Assert.NotNull(scene.FindObject("cabinet-label"));
        Assert.True(scene.TotalTriangleCount > 12000, $"expected a detailed cell, got {scene.TotalTriangleCount} triangles");

        Assert.Equal(SurfaceDetail.BrushedMetal, scene.FindObject("cylinder-barrel", "cyl1")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.PaintedMetal, scene.FindObject("cabinet")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.EpoxyFloor, scene.FindObject("floor")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.Rubber, scene.FindObject("bench-feet")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.PaintedMetal, scene.FindObject("vision-camera", "cam1")!.SceneObject.Material!.Detail);
        Assert.Equal(SurfaceDetail.BrushedMetal, scene.FindObject("vision-part", "cam1")!.SceneObject.Material!.Detail);

        MeshData? rodMesh = scene.FindCylinderRod("cyl1")!.SceneObject.MeshBlueprint;
        Assert.NotNull(rodMesh);
        Assert.True(rodMesh!.Vertices.Length > 100, $"rod mesh has {rodMesh.Vertices.Length} vertices");
        MeshData? barrelMesh = scene.FindObject("cylinder-barrel", "cyl1")!.SceneObject.MeshBlueprint;
        Assert.NotNull(barrelMesh);
        Assert.True(barrelMesh!.Indices.Length / 3 > 600, "barrel group should combine lathe-turned parts and tie-rod nuts");

        // Studio light rig: warm shadow-casting key + cool / warm point fills.
        LightingData lighting = service.Scene.Lighting;
        Assert.NotNull(lighting.DirectionalLight);
        Assert.True(lighting.DirectionalLight!.CastShadows);
        Assert.True(lighting.DirectionalLight.Intensity > 2f);
        Assert.Equal(2, lighting.PointLights.Count);
        Assert.True(lighting.Ambient.Intensity > 0.2f);
        Assert.True(scene.CameraPose.Distance >= 5f);
    }

    private static (Vector3D<float> Min, Vector3D<float> Max) WorldBounds(SceneObjectViewModel vm)
    {
        MeshData mesh = vm.SceneObject.MeshBlueprint ?? throw new Xunit.Sdk.XunitException($"{vm.Name} has no mesh");
        Vector3D<float> offset = vm.SceneObject.Transform.Position;
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        foreach (var vertex in mesh.Vertices)
        {
            Vector3D<float> p = vertex.Position + offset;
            minX = MathF.Min(minX, p.X); maxX = MathF.Max(maxX, p.X);
            minY = MathF.Min(minY, p.Y); maxY = MathF.Max(maxY, p.Y);
            minZ = MathF.Min(minZ, p.Z); maxZ = MathF.Max(maxZ, p.Z);
        }
        return (new Vector3D<float>(minX, minY, minZ), new Vector3D<float>(maxX, maxY, maxZ));
    }

    [Fact]
    public void RefinedModels_GeometrySitsAtExpectedPositions()
    {
        var (_, scene, engine) = BuildCylinderCell();
        SceneObjectViewModel rod = scene.FindCylinderRod("cyl1")!;
        float slotX = rod.SceneObject.Transform.Position.X - PlcSimulationScene.CylinderRodFrontOffset
            + PlcSimulationScene.RodLength / 2f;

        // Barrel group: chamfered cylinders along X around y = 0.40, caps spanning x -0.72..0.30.
        var barrel = WorldBounds(scene.FindObject("cylinder-barrel", "cyl1")!);
        Assert.InRange(barrel.Min.X - slotX, -0.78f, -0.70f);
        Assert.InRange(barrel.Max.X - slotX, 0.26f, 0.34f);
        Assert.InRange(barrel.Min.Y, 0.20f, 0.26f);
        Assert.InRange(barrel.Max.Y, 0.55f, 0.60f);
        Assert.InRange(barrel.Max.Z, 0.17f, 0.21f);

        // Hardware: base bolts on the plate, tie rods / nuts and the clevis pin along Z.
        var hardware = WorldBounds(scene.FindObject("cylinder-hardware", "cyl1")!);
        Assert.InRange(hardware.Min.X - slotX, -1.06f, -0.90f);
        Assert.InRange(hardware.Max.X - slotX, 0.95f, 1.06f);
        Assert.InRange(hardware.Min.Y, 0.04f, 0.08f);
        Assert.InRange(hardware.Max.Y, 0.52f, 0.62f);

        // Rod rest pose: front end flush with the pusher contact face, rear end hidden in the barrel.
        scene.ApplyFrame(engine.FrameAt(0));
        var rodRest = WorldBounds(rod);
        Assert.InRange(rodRest.Max.X - slotX, 0.34f, 0.38f);
        Assert.InRange(rodRest.Min.X - slotX, 0.36f - PlcSimulationScene.RodLength - 0.03f,
            0.36f - PlcSimulationScene.RodLength + 0.03f);
        var pusherRest = WorldBounds(scene.FindCylinderPusher("cyl1")!);
        // The rear boss wraps the rod nut and protrudes ~27 mm behind the 0.36 m contact face.
        Assert.InRange(pusherRest.Min.X - slotX, 0.32f, 0.35f);
        Assert.InRange(pusherRest.Max.X - slotX, 0.39f, 0.44f);

        // Extended pose at t = 310 ms: rod and pusher travel exactly CylinderTravel along +X.
        scene.ApplyFrame(engine.FrameAt(310));
        var rodExtended = WorldBounds(rod);
        Assert.InRange(rodExtended.Max.X - slotX, 0.95f, 1.01f);
        var pusherExtended = WorldBounds(scene.FindCylinderPusher("cyl1")!);
        Assert.InRange(pusherExtended.Min.X - slotX, 0.93f, 0.97f);
        Assert.InRange(pusherExtended.Max.X - slotX, 1.01f, 1.06f);

        // Vision station sits on the bench top: base at y = 0, camera above the fixture, beam between lens and part.
        var visionBase = WorldBounds(scene.FindObject("vision-base", "cam1")!);
        Assert.InRange(visionBase.Min.Y, -0.01f, 0.01f);
        var camera = WorldBounds(scene.FindObject("vision-camera", "cam1")!);
        Assert.InRange(camera.Min.Y, 0.92f, 0.96f);
        Assert.InRange(camera.Max.Y, 1.19f, 1.22f);
        var beam = WorldBounds(scene.FindObject("vision-beam", "cam1")!);
        Assert.InRange(beam.Min.Y, 0.30f, 0.34f);
        Assert.InRange(beam.Max.Y, 0.80f, 0.83f);
        var part = WorldBounds(scene.FindObject("vision-part", "cam1")!);
        Assert.InRange(part.Min.Y, 0.07f, 0.09f);
        Assert.InRange(part.Max.Y, 0.29f, 0.32f);
        Assert.True(beam.Max.X > part.Min.X && beam.Min.X < part.Max.X, "light cone must cover the part");

        // Cabinet stands on the bench (above y = 0) with lamps in front of the door.
        var cabinet = WorldBounds(scene.FindObject("cabinet")!);
        Assert.InRange(cabinet.Min.Y, 0f, 0.02f);
        Assert.InRange(cabinet.Max.Y, 0.98f, 1.02f);
        var lamp = WorldBounds(scene.FindOutputLamp("Q0.0")!);
        Assert.True(lamp.Max.Z > cabinet.Max.Z + 0.01f && lamp.Min.Z < cabinet.Max.Z + 0.01f,
            "output lamp must protrude from the cabinet front");

        // Bench top surface is at y = 0 and the floor lies below the legs.
        var bench = WorldBounds(scene.FindObject("bench")!);
        Assert.InRange(bench.Max.Y, -0.005f, 0.005f);
        var floor = WorldBounds(scene.FindObject("floor")!);
        Assert.InRange(floor.Max.Y, PlcSimulationScene.FloorY - 0.02f, PlcSimulationScene.FloorY + 0.02f);
    }

    [Fact]
    public void OutputLampListIsCappedAtEight()
    {
        var service = new SceneService();
        var scene = new PlcSimulationScene(service);
        var outputs = Enumerable.Range(0, 12).ToDictionary(i => $"Q0.{i}", _ => false);
        var document = new PlcScenarioDocument("1.0", "many", null, 100, 10,
            new PlcProgramDocument("p", null, new List<PlcRungDocument>()), null, null);
        var result = new PlcRunResult("1.0", "many", 100, 10, 11, outputs, new Dictionary<string, bool>(),
            new Dictionary<string, bool>(), new List<PlcTimerState>(), new List<PlcCounterState>(),
            new List<PlcOutputStats>(), new List<PlcPlantStat>(), null, new List<PlcTraceEvent>());

        scene.Build(document, result);
        Assert.Equal(PlcSimulationScene.MaxOutputLamps, scene.LampCount);
        Assert.Equal(8, scene.OutputAddresses.Count);
        Assert.Equal("Q0.0", scene.OutputAddresses[0]);
    }
}
