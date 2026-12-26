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
        Assert.Equal(expectedRodRetractedX + pos * PlcSimulationScene.CylinderTravel / 2f,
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
        Assert.Equal(expectedRodRetractedX + PlcSimulationScene.CylinderTravel / 2f,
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
            expectedRodRetractedX + 0.01f, expectedRodRetractedX + PlcSimulationScene.CylinderTravel / 2f - 0.01f);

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

        scene.ApplyFrame(engine.FrameAt(0));
        Assert.All(parts, part => Assert.False(part.SceneObject.Active));
        Assert.Equal(0f, indicator.SceneObject.Material!.EmissiveIntensity);

        scene.ApplyFrame(engine.FrameAt(100));
        Assert.All(parts, part => Assert.True(part.SceneObject.Active));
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
