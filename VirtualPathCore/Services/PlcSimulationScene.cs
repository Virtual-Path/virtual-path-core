using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Camera framing preset for a generated PLC scene.</summary>
public sealed record PlcCameraPose(Vector3D<float> Target, float Distance, float PitchDegrees, float YawDegrees);

/// <summary>
/// Builds and animates the 3D scene of a closed-loop PLC run on a <see cref="SceneService"/>: double-acting
/// cylinders (barrel + sliding rod + pusher + glowing end sensors), vision stations (camera, inspection light cone,
/// PASS / NG beacon and part), conveyors (frame, belt, rollers, moving parts, running lamp) and a control cabinet
/// whose lamps mirror every PLC output bit. UI-free and headless-testable; positions are derived from
/// <see cref="PlcPlaybackFrame"/> values, never from the OpenGL renderer.
/// </summary>
public sealed class PlcSimulationScene
{
    public const string DynamicTransformMarker = "DynamicTransform";
    public const string PlcRoleProperty = "PlcRole";
    public const string PlcDeviceIdProperty = "PlcDeviceId";

    public const float CylinderTravel = 0.62f;
    public const float CylinderRodBackOffset = -0.10f;
    public const float CylinderRodFrontOffset = 0.36f;
    public const float CylinderPusherThickness = 0.06f;
    public const float CylinderBarrelY = 0.40f;
    public const int MaxOutputLamps = 8;
    public const int ConveyorPartCount = 2;
    public const float ConveyorStartX = -1.35f;
    public const float ConveyorEndX = 1.35f;
    public const float ConveyorPartY = 0.463f;

    // Palette (sRGB 0..1).
    public static readonly Vector4D<float> SlabColor = new(0.14f, 0.17f, 0.21f, 1f);
    public static readonly Vector4D<float> DarkSteel = new(0.22f, 0.24f, 0.28f, 1f);
    public static readonly Vector4D<float> Steel = new(0.38f, 0.42f, 0.47f, 1f);
    public static readonly Vector4D<float> Aluminum = new(0.62f, 0.66f, 0.70f, 1f);
    public static readonly Vector4D<float> BarrelColor = new(0.30f, 0.45f, 0.60f, 1f);
    public static readonly Vector4D<float> Chrome = new(0.82f, 0.85f, 0.88f, 1f);
    public static readonly Vector4D<float> Amber = new(0.90f, 0.62f, 0.16f, 1f);
    public static readonly Vector4D<float> Rubber = new(0.10f, 0.11f, 0.12f, 1f);
    public static readonly Vector4D<float> CameraDark = new(0.16f, 0.18f, 0.22f, 1f);
    public static readonly Vector4D<float> CabinetColor = new(0.20f, 0.23f, 0.27f, 1f);
    public static readonly Vector4D<float> SensorOff = new(0.16f, 0.18f, 0.20f, 1f);
    public static readonly Vector4D<float> SensorOn = new(0.15f, 0.83f, 0.42f, 1f);
    public static readonly Vector4D<float> BeaconIdle = new(0.28f, 0.30f, 0.34f, 1f);
    public static readonly Vector4D<float> BeaconBusy = new(0.20f, 0.65f, 1.00f, 1f);
    public static readonly Vector4D<float> BeaconPass = new(0.15f, 0.86f, 0.45f, 1f);
    public static readonly Vector4D<float> BeaconNg = new(0.95f, 0.28f, 0.28f, 1f);
    public static readonly Vector4D<float> PartNeutral = new(0.52f, 0.56f, 0.60f, 1f);
    public static readonly Vector4D<float> PartBusy = new(0.85f, 0.68f, 0.22f, 1f);
    public static readonly Vector4D<float> PartPass = new(0.15f, 0.80f, 0.42f, 1f);
    public static readonly Vector4D<float> PartNg = new(0.92f, 0.32f, 0.30f, 1f);
    public static readonly Vector4D<float> BeamCyan = new(0.25f, 0.80f, 1.00f, 1f);
    public static readonly Vector4D<float> LampOff = new(0.13f, 0.14f, 0.16f, 1f);
    public static readonly Vector4D<float> LampOn = new(0.20f, 0.92f, 0.50f, 1f);
    public static readonly Vector4D<float> RunIndicatorOn = new(0.20f, 0.92f, 0.50f, 1f);

    private const float Gap = 0.35f;
    private const float ActiveEmissive = 1.8f;

    private sealed class CylinderVisual
    {
        public string DeviceId = "";
        public string? RetractedInput;
        public string? ExtendedInput;
        public float SlotX;
        public SceneObjectViewModel Rod = null!;
        public SceneObjectViewModel Pusher = null!;
        public SceneObjectViewModel RetractedSensor = null!;
        public SceneObjectViewModel ExtendedSensor = null!;
        public bool? RetractedOn;
        public bool? ExtendedOn;
    }

    private sealed class VisionVisual
    {
        public string DeviceId = "";
        public SceneObjectViewModel Beam = null!;
        public SceneObjectViewModel Beacon = null!;
        public SceneObjectViewModel Part = null!;
        public string? AppliedState;
    }

    private sealed class ConveyorVisual
    {
        public string DeviceId = "";
        public float SlotX;
        public double SpacingMs;
        public SceneObjectViewModel[] Parts = Array.Empty<SceneObjectViewModel>();
        public SceneObjectViewModel Indicator = null!;
        public bool? AppliedRunning;
    }

    private sealed class LampVisual
    {
        public string Address = "";
        public SceneObjectViewModel Lamp = null!;
        public bool? AppliedOn;
    }

    private readonly SceneService _scene;
    private readonly List<SceneObjectViewModel> _roots = new();
    private readonly List<CylinderVisual> _cylinders = new();
    private readonly List<VisionVisual> _visions = new();
    private readonly List<ConveyorVisual> _conveyors = new();
    private readonly List<LampVisual> _lamps = new();
    private readonly Dictionary<string, PlcDeviceDocument> _deviceMap = new(StringComparer.Ordinal);
    private string[] _outputAddresses = Array.Empty<string>();

    public PlcSimulationScene(SceneService scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    public bool IsBuilt { get; private set; }
    public PlcScenarioDocument? Document { get; private set; }
    public PlcRunResult? Result { get; private set; }
    public PlcCameraPose CameraPose { get; private set; } = new(new Vector3D<float>(0f, 0.5f, 0f), 5.0f, -20f, -145f);

    public int TotalObjectCount => _roots.Count;
    public int CylinderCount => _cylinders.Count;
    public int VisionCount => _visions.Count;
    public int ConveyorCount => _conveyors.Count;
    public int LampCount => _lamps.Count;
    public IReadOnlyList<string> OutputAddresses => _outputAddresses;

    public SceneObjectViewModel? FindObject(string role, string? deviceId = null)
    {
        foreach (SceneObjectViewModel vm in _roots)
        {
            if (!string.Equals(vm.SceneObject.GetCustomProperty<string>(PlcRoleProperty), role, StringComparison.Ordinal))
                continue;
            if (deviceId == null
                || string.Equals(vm.SceneObject.GetCustomProperty<string>(PlcDeviceIdProperty), deviceId, StringComparison.Ordinal))
                return vm;
        }
        return null;
    }

    public SceneObjectViewModel? FindOutputLamp(string address)
        => _lamps.FirstOrDefault(l => string.Equals(l.Address, address, StringComparison.Ordinal))?.Lamp;

    public SceneObjectViewModel? FindCylinderRod(string deviceId)
        => _cylinders.FirstOrDefault(c => string.Equals(c.DeviceId, deviceId, StringComparison.Ordinal))?.Rod;

    public SceneObjectViewModel? FindCylinderPusher(string deviceId)
        => _cylinders.FirstOrDefault(c => string.Equals(c.DeviceId, deviceId, StringComparison.Ordinal))?.Pusher;

    /// <summary>Removes every object created by this scene from the <see cref="SceneService"/>.</summary>
    public void Clear()
    {
        foreach (SceneObjectViewModel root in _roots)
        {
            if (_scene.SceneObjects.Contains(root))
                _scene.RemoveObject(root);
        }
        _roots.Clear();
        _cylinders.Clear();
        _visions.Clear();
        _conveyors.Clear();
        _lamps.Clear();
        _deviceMap.Clear();
        _outputAddresses = Array.Empty<string>();
        IsBuilt = false;
        Document = null;
        Result = null;
        _scene.InvalidateRenderCache();
        _scene.Invalidate();
    }

    /// <summary>Rebuilds the complete 3D scene for a scenario document and its run result.</summary>
    public void Build(PlcScenarioDocument document, PlcRunResult result)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(result);
        Clear();
        Document = document;
        Result = result;

        List<PlcDeviceDocument> devices = document.Devices.Where(d => !string.IsNullOrWhiteSpace(d.Id)).ToList();
        foreach (PlcDeviceDocument device in devices)
            _deviceMap[device.Id!] = device;

        float[] widths = devices.Select(DeviceWidth).ToArray();
        float devicesWidth = widths.Sum() + (devices.Count > 1 ? Gap * (devices.Count - 1) : 0f);
        float cursor = -devicesWidth / 2f;
        for (int i = 0; i < devices.Count; i++)
        {
            PlcDeviceDocument device = devices[i];
            float cx = cursor + widths[i] / 2f;
            cursor += widths[i] + Gap;
            if (device.IsCylinder)
                BuildCylinder(device, cx);
            else if (device.IsVisionStation)
                BuildVisionStation(device, cx);
            else if (device.IsConveyor)
                BuildConveyor(device, cx);
        }

        var outputAddresses = new SortedSet<string>(StringComparer.Ordinal);
        foreach (string address in result.Outputs.Keys)
            AddIfPresent(outputAddresses, address);
        foreach (PlcDeviceDocument device in devices)
        {
            AddIfPresent(outputAddresses, device.ExtendOutput);
            AddIfPresent(outputAddresses, device.RetractOutput);
            AddIfPresent(outputAddresses, device.TriggerOutput);
            AddIfPresent(outputAddresses, device.RunOutput);
        }
        _outputAddresses = outputAddresses.Take(MaxOutputLamps).ToArray();

        float half = Math.Max(devicesWidth / 2f, 1.0f);
        float cabinetX = -half - 0.50f;
        BuildCabinet(cabinetX, _outputAddresses);

        float slabMinX = -half - 0.90f;
        float slabMaxX = half + 0.15f;
        float slabCenterX = (slabMinX + slabMaxX) / 2f;
        float slabWidth = slabMaxX - slabMinX;
        AddBox("PLC bench", new Vector3D<float>(slabCenterX, -0.04f, -0.10f), new Vector3D<float>(slabWidth, 0.08f, 1.75f),
            SlabColor, metallic: 0.10f, roughness: 0.85f, role: "bench");

        float distance = Math.Clamp(slabWidth * 1.12f + 1.35f, 4.0f, 9.5f);
        CameraPose = new PlcCameraPose(new Vector3D<float>(slabCenterX, 0.52f, -0.05f), distance, -20f, -145f);
        IsBuilt = true;
        _scene.InvalidateRenderCache();
        _scene.Invalidate();
    }

    /// <summary>Applies a playback frame: cylinder rod/pusher travel, sensor + beacon + part colours, conveyor parts, output lamps.</summary>
    public void ApplyFrame(PlcPlaybackFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!IsBuilt)
            return;

        bool materialsDirty = false;

        foreach (CylinderVisual cylinder in _cylinders)
        {
            PlcDeviceFrame? deviceFrame = frame.Device(cylinder.DeviceId);
            float pos = Math.Clamp(deviceFrame?.Position ?? 0f, 0f, 1f);
            float rodCenterX = cylinder.SlotX + (CylinderRodBackOffset + CylinderRodFrontOffset) / 2f + pos * CylinderTravel / 2f;
            cylinder.Rod.SceneObject.Transform.Position = new Vector3D<float>(rodCenterX, CylinderBarrelY, 0f);
            cylinder.Pusher.SceneObject.Transform.Position =
                new Vector3D<float>(cylinder.SlotX + CylinderRodFrontOffset + pos * CylinderTravel + CylinderPusherThickness / 2f,
                    CylinderBarrelY, 0f);

            bool retractedOn = frame.Bit(cylinder.RetractedInput);
            if (cylinder.RetractedOn != retractedOn)
            {
                SetStateColor(cylinder.RetractedSensor, retractedOn ? SensorOn : SensorOff, retractedOn ? ActiveEmissive : 0f);
                cylinder.RetractedOn = retractedOn;
                materialsDirty = true;
            }
            bool extendedOn = frame.Bit(cylinder.ExtendedInput);
            if (cylinder.ExtendedOn != extendedOn)
            {
                SetStateColor(cylinder.ExtendedSensor, extendedOn ? SensorOn : SensorOff, extendedOn ? ActiveEmissive : 0f);
                cylinder.ExtendedOn = extendedOn;
                materialsDirty = true;
            }
        }

        foreach (VisionVisual vision in _visions)
        {
            string state = frame.Device(vision.DeviceId)?.State ?? "IDLE";
            if (string.Equals(vision.AppliedState, state, StringComparison.Ordinal))
                continue;
            switch (state)
            {
                case "BUSY":
                    SetStateColor(vision.Beacon, BeaconBusy, ActiveEmissive);
                    SetStateColor(vision.Part, PartBusy, 0.55f);
                    vision.Beam.SceneObject.Active = true;
                    break;
                case "PASS":
                    SetStateColor(vision.Beacon, BeaconPass, ActiveEmissive);
                    SetStateColor(vision.Part, PartPass, 0.70f);
                    vision.Beam.SceneObject.Active = false;
                    break;
                case "NG":
                    SetStateColor(vision.Beacon, BeaconNg, ActiveEmissive);
                    SetStateColor(vision.Part, PartNg, 0.70f);
                    vision.Beam.SceneObject.Active = false;
                    break;
                default:
                    SetStateColor(vision.Beacon, BeaconIdle, 0f);
                    SetStateColor(vision.Part, PartNeutral, 0f);
                    vision.Beam.SceneObject.Active = false;
                    break;
            }
            vision.AppliedState = state;
            materialsDirty = true;
        }

        foreach (ConveyorVisual conveyor in _conveyors)
        {
            PlcDeviceFrame? deviceFrame = frame.Device(conveyor.DeviceId);
            bool running = deviceFrame != null && string.Equals(deviceFrame.State, "RUNNING", StringComparison.Ordinal);
            if (conveyor.AppliedRunning != running)
            {
                SetStateColor(conveyor.Indicator, running ? RunIndicatorOn : LampOff, running ? ActiveEmissive : 0f);
                conveyor.AppliedRunning = running;
                materialsDirty = true;
            }
            if (!running)
            {
                foreach (SceneObjectViewModel part in conveyor.Parts)
                    part.SceneObject.Active = false;
                continue;
            }
            double spacing = Math.Max(1.0, conveyor.SpacingMs);
            double runElapsed = Math.Max(0.0, deviceFrame!.RunElapsedMs);
            int count = conveyor.Parts.Length;
            for (int i = 0; i < count; i++)
            {
                double phase = (runElapsed / spacing + (double)i / count) % 1.0;
                float x = conveyor.SlotX + ConveyorStartX + (float)phase * (ConveyorEndX - ConveyorStartX);
                conveyor.Parts[i].SceneObject.Active = true;
                conveyor.Parts[i].SceneObject.Transform.Position = new Vector3D<float>(x, ConveyorPartY, 0f);
            }
        }

        foreach (LampVisual lamp in _lamps)
        {
            bool on = frame.TryGetBit(lamp.Address, out bool value) && value;
            if (lamp.AppliedOn == on)
                continue;
            SetStateColor(lamp.Lamp, on ? LampOn : LampOff, on ? ActiveEmissive : 0f);
            lamp.AppliedOn = on;
            materialsDirty = true;
        }

        if (materialsDirty)
            _scene.InvalidateRenderCache();
        _scene.Invalidate();
    }

    private static float DeviceWidth(PlcDeviceDocument device)
    {
        if (device.IsCylinder) return 2.1f;
        if (device.IsVisionStation) return 1.15f;
        if (device.IsConveyor) return 3.25f;
        return 1.2f;
    }

    private void BuildCylinder(PlcDeviceDocument device, float cx)
    {
        string id = device.Id!;
        var rotateX = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitZ, -MathF.PI / 2f);
        AddBox($"Cylinder {id} base", new Vector3D<float>(cx, 0.025f, 0f), new Vector3D<float>(2.1f, 0.05f, 0.85f),
            DarkSteel, metallic: 0.2f, roughness: 0.65f, role: "cylinder-base", deviceId: id);
        AddBox($"Cylinder {id} rear bracket", new Vector3D<float>(cx - 0.74f, 0.31f, 0f), new Vector3D<float>(0.16f, 0.52f, 0.56f),
            Steel, metallic: 0.35f, roughness: 0.5f, role: "cylinder-bracket", deviceId: id);
        AddCylinder($"Cylinder {id} barrel", new Vector3D<float>(cx - 0.20f, CylinderBarrelY, 0f),
            new Vector3D<float>(0.30f, 0.86f, 0.30f), rotateX, BarrelColor, metallic: 0.45f, roughness: 0.45f,
            role: "cylinder-barrel", deviceId: id);
        AddCylinder($"Cylinder {id} front cap", new Vector3D<float>(cx + 0.25f, CylinderBarrelY, 0f),
            new Vector3D<float>(0.34f, 0.07f, 0.34f), rotateX, Aluminum, metallic: 0.55f, roughness: 0.35f,
            role: "cylinder-cap", deviceId: id);

        float rodLength = CylinderRodFrontOffset + CylinderTravel - CylinderRodBackOffset;
        float rodCenterX = cx + (CylinderRodBackOffset + CylinderRodFrontOffset) / 2f;
        SceneObjectViewModel rod = AddCylinder($"Cylinder {id} rod", new Vector3D<float>(rodCenterX, CylinderBarrelY, 0f),
            new Vector3D<float>(0.085f, rodLength, 0.085f), rotateX, Chrome, metallic: 0.85f, roughness: 0.22f,
            role: "cylinder-rod", deviceId: id, dynamicTransform: true);
        SceneObjectViewModel pusher = AddBox($"Cylinder {id} pusher",
            new Vector3D<float>(cx + CylinderRodFrontOffset + CylinderPusherThickness / 2f, CylinderBarrelY, 0f),
            new Vector3D<float>(CylinderPusherThickness, 0.40f, 0.40f), Amber, metallic: 0.3f, roughness: 0.5f,
            role: "cylinder-pusher", deviceId: id, dynamicTransform: true);

        SceneObjectViewModel sensorRetracted = AddBox($"Cylinder {id} sensor retracted",
            new Vector3D<float>(cx - 0.55f, 0.12f, 0.36f), new Vector3D<float>(0.09f, 0.11f, 0.09f), SensorOff,
            metallic: 0.1f, roughness: 0.5f, role: "sensor-retracted", deviceId: id);
        SceneObjectViewModel sensorExtended = AddBox($"Cylinder {id} sensor extended",
            new Vector3D<float>(cx + 0.95f, 0.12f, 0.36f), new Vector3D<float>(0.09f, 0.11f, 0.09f), SensorOff,
            metallic: 0.1f, roughness: 0.5f, role: "sensor-extended", deviceId: id);

        _cylinders.Add(new CylinderVisual
        {
            DeviceId = id,
            RetractedInput = device.RetractedInput,
            ExtendedInput = device.ExtendedInput,
            SlotX = cx,
            Rod = rod,
            Pusher = pusher,
            RetractedSensor = sensorRetracted,
            ExtendedSensor = sensorExtended
        });
    }

    private void BuildVisionStation(PlcDeviceDocument device, float cx)
    {
        string id = device.Id!;
        float centerX = cx + 0.02f;
        AddBox($"Vision {id} base", new Vector3D<float>(cx, 0.025f, 0f), new Vector3D<float>(1.1f, 0.05f, 0.80f),
            DarkSteel, metallic: 0.2f, roughness: 0.65f, role: "vision-base", deviceId: id);
        AddBox($"Vision {id} post", new Vector3D<float>(cx - 0.42f, 0.63f, 0f), new Vector3D<float>(0.08f, 1.16f, 0.08f),
            Steel, metallic: 0.4f, roughness: 0.45f, role: "vision-post", deviceId: id);
        AddBox($"Vision {id} arm", new Vector3D<float>(cx - 0.22f, 1.215f, 0f), new Vector3D<float>(0.48f, 0.07f, 0.08f),
            Steel, metallic: 0.4f, roughness: 0.45f, role: "vision-arm", deviceId: id);
        AddBox($"Vision {id} camera", new Vector3D<float>(centerX, 1.07f, 0f), new Vector3D<float>(0.26f, 0.26f, 0.26f),
            CameraDark, metallic: 0.3f, roughness: 0.45f, role: "vision-camera", deviceId: id);
        AddCylinder($"Vision {id} lens", new Vector3D<float>(centerX, 0.88f, 0f), new Vector3D<float>(0.18f, 0.14f, 0.18f),
            Quaternion<float>.Identity, Aluminum, metallic: 0.6f, roughness: 0.3f, role: "vision-lens", deviceId: id);
        SceneObjectViewModel part = AddBox($"Vision {id} part", new Vector3D<float>(centerX, 0.17f, 0f),
            new Vector3D<float>(0.24f, 0.24f, 0.24f), PartNeutral, metallic: 0.25f, roughness: 0.55f,
            role: "vision-part", deviceId: id);
        SceneObjectViewModel beam = AddCone($"Vision {id} beam", new Vector3D<float>(centerX, 0.55f, 0f),
            new Vector3D<float>(0.62f, 0.52f, 0.62f), Quaternion<float>.Identity, BeamCyan, metallic: 0.0f, roughness: 0.4f,
            emissiveIntensity: 1.4f, role: "vision-beam", deviceId: id);
        beam.SceneObject.Active = false;
        SceneObjectViewModel beacon = AddSphere($"Vision {id} beacon", new Vector3D<float>(cx - 0.42f, 1.30f, 0f),
            new Vector3D<float>(0.16f, 0.16f, 0.16f), BeaconIdle, metallic: 0.1f, roughness: 0.35f, role: "vision-beacon",
            deviceId: id);
        _visions.Add(new VisionVisual
        {
            DeviceId = id,
            Beam = beam,
            Beacon = beacon,
            Part = part
        });
    }

    private void BuildConveyor(PlcDeviceDocument device, float cx)
    {
        string id = device.Id!;
        var rotateX = Quaternion<float>.CreateFromAxisAngle(Vector3D<float>.UnitX, MathF.PI / 2f);
        AddBox($"Conveyor {id} frame", new Vector3D<float>(cx, 0.26f, 0f), new Vector3D<float>(3.0f, 0.12f, 0.82f),
            Steel, metallic: 0.35f, roughness: 0.55f, role: "conveyor-frame", deviceId: id);
        AddBox($"Conveyor {id} belt", new Vector3D<float>(cx, 0.345f, 0f), new Vector3D<float>(2.9f, 0.035f, 0.62f),
            Rubber, metallic: 0.05f, roughness: 0.85f, role: "conveyor-belt", deviceId: id);
        AddBox($"Conveyor {id} rail front", new Vector3D<float>(cx, 0.375f, 0.335f), new Vector3D<float>(2.94f, 0.06f, 0.05f),
            Aluminum, metallic: 0.55f, roughness: 0.35f, role: "conveyor-rail", deviceId: id);
        AddBox($"Conveyor {id} rail back", new Vector3D<float>(cx, 0.375f, -0.335f), new Vector3D<float>(2.94f, 0.06f, 0.05f),
            Aluminum, metallic: 0.55f, roughness: 0.35f, role: "conveyor-rail", deviceId: id);
        foreach (float dx in new[] { -1.35f, 1.35f })
        {
            foreach (float dz in new[] { -0.32f, 0.32f })
            {
                AddBox($"Conveyor {id} leg", new Vector3D<float>(cx + dx, 0.10f, dz), new Vector3D<float>(0.08f, 0.20f, 0.08f),
                    DarkSteel, metallic: 0.25f, roughness: 0.6f, role: "conveyor-leg", deviceId: id);
            }
        }
        foreach (float dx in new[] { -1.44f, 1.44f })
        {
            AddCylinder($"Conveyor {id} roller", new Vector3D<float>(cx + dx, 0.345f, 0f), new Vector3D<float>(0.11f, 0.64f, 0.11f),
                rotateX, Aluminum, metallic: 0.6f, roughness: 0.3f, role: "conveyor-roller", deviceId: id);
        }

        var parts = new SceneObjectViewModel[ConveyorPartCount];
        for (int i = 0; i < parts.Length; i++)
        {
            parts[i] = AddBox($"Conveyor {id} part {i + 1}",
                new Vector3D<float>(cx + ConveyorStartX, ConveyorPartY, 0f), new Vector3D<float>(0.22f, 0.20f, 0.22f),
                Amber, metallic: 0.3f, roughness: 0.5f, role: "conveyor-part", deviceId: id, dynamicTransform: true);
            parts[i].SceneObject.Active = false;
        }
        SceneObjectViewModel indicator = AddSphere($"Conveyor {id} lamp", new Vector3D<float>(cx - 1.42f, 0.34f, 0.44f),
            new Vector3D<float>(0.10f, 0.10f, 0.10f), LampOff, metallic: 0.1f, roughness: 0.4f, role: "conveyor-lamp", deviceId: id);

        _conveyors.Add(new ConveyorVisual
        {
            DeviceId = id,
            SlotX = cx,
            SpacingMs = device.ResolvedSpacingMs,
            Parts = parts,
            Indicator = indicator
        });
    }

    private void BuildCabinet(float x, IReadOnlyList<string> lampAddresses)
    {
        AddBox("PLC control cabinet", new Vector3D<float>(x, 0.48f, -0.45f), new Vector3D<float>(0.46f, 0.96f, 0.30f),
            CabinetColor, metallic: 0.3f, roughness: 0.55f, role: "cabinet");
        for (int i = 0; i < lampAddresses.Count; i++)
        {
            float y = 0.88f - i * 0.115f;
            SceneObjectViewModel lamp = AddSphere($"PLC output {lampAddresses[i]}", new Vector3D<float>(x, y, -0.285f),
                new Vector3D<float>(0.085f, 0.085f, 0.085f), LampOff, metallic: 0.1f, roughness: 0.4f, role: "output-lamp");
            _lamps.Add(new LampVisual { Address = lampAddresses[i], Lamp = lamp });
        }
    }

    private SceneObjectViewModel AddBox(string name, Vector3D<float> position, Vector3D<float> scale, Vector4D<float> albedo,
        float metallic = 0.3f, float roughness = 0.5f, float emissiveIntensity = 0f, string? role = null, string? deviceId = null,
        bool dynamicTransform = false, Quaternion<float>? rotation = null)
        => AddPrimitive(SceneObjectViewModel.CreateCube(name), name, position, scale, rotation ?? Quaternion<float>.Identity,
            albedo, metallic, roughness, emissiveIntensity, role, deviceId, dynamicTransform);

    private SceneObjectViewModel AddCylinder(string name, Vector3D<float> position, Vector3D<float> scale, Quaternion<float> rotation,
        Vector4D<float> albedo, float metallic = 0.3f, float roughness = 0.5f, float emissiveIntensity = 0f, string? role = null,
        string? deviceId = null, bool dynamicTransform = false)
        => AddPrimitive(SceneObjectViewModel.CreateCylinder(name), name, position, scale, rotation, albedo, metallic, roughness,
            emissiveIntensity, role, deviceId, dynamicTransform);

    private SceneObjectViewModel AddSphere(string name, Vector3D<float> position, Vector3D<float> scale, Vector4D<float> albedo,
        float metallic = 0.3f, float roughness = 0.5f, float emissiveIntensity = 0f, string? role = null, string? deviceId = null)
        => AddPrimitive(SceneObjectViewModel.CreateSphere(name), name, position, scale, Quaternion<float>.Identity, albedo, metallic,
            roughness, emissiveIntensity, role, deviceId, false);

    private SceneObjectViewModel AddCone(string name, Vector3D<float> position, Vector3D<float> scale, Quaternion<float> rotation,
        Vector4D<float> albedo, float metallic = 0.3f, float roughness = 0.5f, float emissiveIntensity = 0f, string? role = null,
        string? deviceId = null)
        => AddPrimitive(SceneObjectViewModel.CreateCone(name), name, position, scale, rotation, albedo, metallic, roughness,
            emissiveIntensity, role, deviceId, false);

    private SceneObjectViewModel AddPrimitive(SceneObjectViewModel vm, string name, Vector3D<float> position, Vector3D<float> scale,
        Quaternion<float> rotation, Vector4D<float> albedo, float metallic, float roughness, float emissiveIntensity, string? role,
        string? deviceId, bool dynamicTransform)
    {
        vm.Name = name;
        SceneObject sceneObject = vm.SceneObject;
        sceneObject.Transform.Position = position;
        sceneObject.Transform.Scale = scale;
        sceneObject.Transform.Rotation = rotation;
        if (dynamicTransform)
            sceneObject.SetCustomProperty(DynamicTransformMarker, "1");
        if (role != null)
            sceneObject.SetCustomProperty(PlcRoleProperty, role);
        if (deviceId != null)
            sceneObject.SetCustomProperty(PlcDeviceIdProperty, deviceId);
        Material? material = sceneObject.Material;
        if (material != null)
        {
            material.Name = "Plc_" + (role ?? "part");
            material.Albedo = albedo;
            material.Metallic = metallic;
            material.Roughness = roughness;
            material.Detail = SurfaceDetail.None;
            material.DetailScale = 1f;
            if (emissiveIntensity > 0f)
            {
                material.Emissive = new Vector3D<float>(albedo.X, albedo.Y, albedo.Z);
                material.EmissiveIntensity = emissiveIntensity;
            }
            else
            {
                material.Emissive = Vector3D<float>.Zero;
                material.EmissiveIntensity = 0f;
            }
        }
        _scene.AddExisting(vm);
        _roots.Add(vm);
        return vm;
    }

    private static void SetStateColor(SceneObjectViewModel vm, Vector4D<float> color, float emissiveIntensity)
    {
        Material? material = vm.SceneObject.Material;
        if (material == null)
            return;
        material.Albedo = color;
        material.Emissive = new Vector3D<float>(color.X, color.Y, color.Z);
        material.EmissiveIntensity = emissiveIntensity;
        material.Name = emissiveIntensity > 0f ? "Plc_on" : "Plc_off";
    }

    private static void AddIfPresent(ISet<string> set, string? address)
    {
        if (!string.IsNullOrWhiteSpace(address))
            set.Add(address.Trim());
    }
}
