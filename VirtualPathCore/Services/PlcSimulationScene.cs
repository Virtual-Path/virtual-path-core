using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>Camera framing preset for a generated PLC scene.</summary>
public sealed record PlcCameraPose(Vector3D<float> Target, float Distance, float PitchDegrees, float YawDegrees);

/// <summary>
/// Builds and animates the 3D scene of a closed-loop PLC run on a <see cref="SceneService"/>. Geometry is built
/// from chamfered <see cref="MeshBuilder"/> primitives and merged per material (brushed aluminium profiles and
/// cylinder barrel, painted steel bases and cabinet, chrome rods, brass pneumatic fittings, blue PU hoses, rubber
/// belts / feet / cables, cardboard cartons), on a framed workbench with an epoxy factory floor and a studio light
/// rig (warm shadow-casting key + cool / warm fills). Moving assemblies (cylinder rod, pusher plate, conveyor
/// cartons, LED lenses) carry the <c>DynamicTransform</c> custom property so the renderer never bakes them into
/// static batches. UI-free and headless-testable: every animated position and colour derives from
/// <see cref="PlcPlaybackFrame"/> values, never from the OpenGL renderer.
/// </summary>
public sealed class PlcSimulationScene
{
    public const string DynamicTransformMarker = "DynamicTransform";
    public const string PlcRoleProperty = "PlcRole";
    public const string PlcDeviceIdProperty = "PlcDeviceId";

    public const float CylinderTravel = 0.62f;
    public const float CylinderBarrelRadius = 0.15f;
    public const float CylinderRodBackOffset = -0.10f;
    public const float CylinderRodFrontOffset = 0.36f;
    public const float CylinderPusherThickness = 0.06f;
    public const float CylinderBarrelY = 0.40f;
    public const int MaxOutputLamps = 8;
    public const int ConveyorPartCount = 2;
    public const float ConveyorStartX = -1.35f;
    public const float ConveyorEndX = 1.35f;
    public const float ConveyorPartY = 0.46f;

    /// <summary>Length of the piston rod mesh: always keeps its rear end hidden inside the opaque barrel.</summary>
    public const float RodLength = 0.95f;
    /// <summary>Top of the epoxy floor; the workbench legs and foot pads stand on it.</summary>
    public const float FloorY = -0.89f;

    // Palette (sRGB 0..1). Dynamic state colours are compared by tests, keep their exact values.
    public static readonly Vector4D<float> SlabColor = new(0.20f, 0.23f, 0.28f, 1f);
    public static readonly Vector4D<float> DarkSteel = new(0.22f, 0.24f, 0.28f, 1f);
    public static readonly Vector4D<float> Steel = new(0.42f, 0.45f, 0.50f, 1f);
    public static readonly Vector4D<float> Aluminum = new(0.70f, 0.73f, 0.77f, 1f);
    public static readonly Vector4D<float> BarrelColor = new(0.62f, 0.66f, 0.70f, 1f);
    public static readonly Vector4D<float> Chrome = new(0.84f, 0.86f, 0.89f, 1f);
    public static readonly Vector4D<float> Amber = new(0.90f, 0.62f, 0.16f, 1f);
    public static readonly Vector4D<float> Rubber = new(0.06f, 0.065f, 0.07f, 1f);
    public static readonly Vector4D<float> CameraDark = new(0.14f, 0.16f, 0.20f, 1f);
    public static readonly Vector4D<float> CabinetColor = new(0.52f, 0.56f, 0.60f, 1f);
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
    // Refinement palette.
    public static readonly Vector4D<float> Brass = new(0.78f, 0.60f, 0.24f, 1f);
    public static readonly Vector4D<float> HoseBlue = new(0.10f, 0.36f, 0.70f, 1f);
    public static readonly Vector4D<float> SensorBodyColor = new(0.09f, 0.10f, 0.12f, 1f);
    public static readonly Vector4D<float> CartonColor = new(0.60f, 0.46f, 0.30f, 1f);
    public static readonly Vector4D<float> TapeColor = new(0.80f, 0.72f, 0.56f, 1f);
    public static readonly Vector4D<float> FloorColor = new(0.15f, 0.17f, 0.20f, 1f);
    public static readonly Vector4D<float> LabelYellow = new(0.92f, 0.70f, 0.12f, 1f);
    public static readonly Vector4D<float> LensGlass = new(0.05f, 0.11f, 0.20f, 1f);
    public static readonly Vector4D<float> RingLightColor = new(0.95f, 0.94f, 0.88f, 1f);

    private const float Gap = 0.35f;
    private const float ActiveEmissive = 1.8f;
    private const float CartonTapeOffsetY = 0.102f;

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
        public SceneObjectViewModel[] Tapes = Array.Empty<SceneObjectViewModel>();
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

    /// <summary>Total triangles across every mesh created by this scene (static groups + dynamic parts).</summary>
    public int TotalTriangleCount
    {
        get
        {
            int triangles = 0;
            foreach (SceneObjectViewModel root in _roots)
            {
                MeshData? mesh = root.SceneObject.MeshBlueprint;
                if (mesh != null)
                    triangles += mesh.Indices.Length / 3;
            }
            return triangles;
        }
    }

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
        float slabMinX = -half - 0.95f;
        float slabMaxX = half + 0.20f;
        float slabWidth = slabMaxX - slabMinX;
        float slabCenterX = (slabMinX + slabMaxX) / 2f;

        BuildCabinet(-half - 0.52f, -0.45f, _outputAddresses);
        BuildBenchAndFloor(slabMinX, slabMaxX, slabCenterX, slabWidth);
        ApplyStageLighting(_scene, slabCenterX, slabWidth);

        float distance = Math.Clamp(slabWidth * 1.18f + 1.25f, 5.0f, 11.0f);
        CameraPose = new PlcCameraPose(new Vector3D<float>(slabCenterX, 0.16f, -0.06f), distance, -20f, -145f);
        IsBuilt = true;
        _scene.InvalidateRenderCache();
        _scene.Invalidate();
    }

    /// <summary>Applies a playback frame: cylinder rod/pusher travel, sensor + beacon + part colours, conveyor cartons, output lamps.</summary>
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
            // The rod mesh is centred on its own origin and its rear end stays hidden inside the barrel.
            cylinder.Rod.SceneObject.Transform.Position = new Vector3D<float>(
                cylinder.SlotX + CylinderRodFrontOffset + pos * CylinderTravel - RodLength / 2f, CylinderBarrelY, 0f);
            cylinder.Pusher.SceneObject.Transform.Position = new Vector3D<float>(
                cylinder.SlotX + CylinderRodFrontOffset + pos * CylinderTravel + CylinderPusherThickness / 2f, CylinderBarrelY, 0f);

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
                foreach (SceneObjectViewModel tape in conveyor.Tapes)
                    tape.SceneObject.Active = false;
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
                conveyor.Tapes[i].SceneObject.Active = true;
                conveyor.Tapes[i].SceneObject.Transform.Position = new Vector3D<float>(x, ConveyorPartY + CartonTapeOffsetY, 0f);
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

    // ---- Scene parts -----------------------------------------------------------------------------------------------

    private static void ApplyStageLighting(SceneService scene, float centerX, float span)
    {
        LightingData lighting = scene.Scene.Lighting;
        lighting.Ambient.Intensity = 0.42f;
        lighting.Ambient.Color = new Vector3D<float>(0.50f, 0.55f, 0.65f);
        lighting.DirectionalLight = new DirectionalLight
        {
            Name = "PLC Key",
            Enabled = true,
            Direction = Vector3D.Normalize(new Vector3D<float>(0.58f, -0.62f, -0.42f)),
            Color = new Vector3D<float>(1.0f, 0.88f, 0.72f),
            Intensity = 4.0f,
            CastShadows = true,
            ShadowStrength = 0.90f
        };
        lighting.PointLights.Clear();
        lighting.SpotLights.Clear();
        lighting.PointLights.Add(new PointLight
        {
            Name = "PLC Cool Fill",
            Position = new Vector3D<float>(centerX - span * 0.30f, 1.75f, 0.85f),
            Color = new Vector3D<float>(0.72f, 0.84f, 1.0f),
            Intensity = 2.4f,
            Constant = 1f,
            Linear = 0.09f,
            Quadratic = 0.032f,
            Distance = 30f
        });
        lighting.PointLights.Add(new PointLight
        {
            Name = "PLC Warm Fill",
            Position = new Vector3D<float>(centerX + span * 0.30f, 1.65f, 0.65f),
            Color = new Vector3D<float>(1.0f, 0.78f, 0.56f),
            Intensity = 1.8f,
            Constant = 1f,
            Linear = 0.09f,
            Quadratic = 0.032f,
            Distance = 30f
        });
    }

    private void BuildBenchAndFloor(float slabMinX, float slabMaxX, float slabCenterX, float slabWidth)
    {
        // Factory floor with epoxy detail under the workbench.
        var floor = new MeshBuilder();
        floor.AddBox(new Vector3D<float>(slabCenterX, FloorY - 0.02f, -0.10f),
            new Vector3D<float>(slabWidth + 2.8f, 0.04f, 3.6f), 0f);
        AddMeshPart("PLC floor", floor, Vector3D<float>.Zero, FloorColor, metallic: 0.05f, roughness: 0.55f,
            detail: SurfaceDetail.EpoxyFloor, detailScale: 0.5f, role: "floor");

        // Steel workbench top with a beveled edge and lower shelf.
        var painted = new MeshBuilder();
        painted.AddBox(new Vector3D<float>(slabCenterX, -0.03f, -0.06f), new Vector3D<float>(slabWidth, 0.06f, 1.62f), 0.014f);
        painted.AddBox(new Vector3D<float>(slabCenterX, -0.74f, -0.06f), new Vector3D<float>(slabWidth - 0.34f, 0.025f, 1.18f), 0.008f);
        AddMeshPart("PLC bench", painted, Vector3D<float>.Zero, SlabColor, metallic: 0.35f, roughness: 0.50f,
            detail: SurfaceDetail.PaintedMetal, role: "bench");

        // Brushed aluminium extrusion legs and cross braces.
        float legTopY = -0.06f;
        float legBottomY = FloorY + 0.03f;
        float legHeight = legTopY - legBottomY;
        float legCenterY = (legTopY + legBottomY) / 2f;
        float legX0 = slabMinX + 0.17f;
        float legX1 = slabMaxX - 0.17f;
        var profile = new MeshBuilder();
        foreach (float lx in new[] { legX0, legX1 })
        {
            foreach (float lz in new[] { -0.76f, 0.64f })
            {
                profile.AddBox(new Vector3D<float>(lx, legCenterY, lz), new Vector3D<float>(0.085f, legHeight, 0.085f), 0.012f);
                profile.AddBox(new Vector3D<float>(lx, -0.075f, lz), new Vector3D<float>(0.14f, 0.03f, 0.14f), 0.008f);
                profile.AddBox(new Vector3D<float>(lx, -0.855f, lz), new Vector3D<float>(0.12f, 0.018f, 0.12f), 0.006f);
            }
        }
        profile.AddBar(new Vector3D<float>(legX0, -0.30f, -0.76f), new Vector3D<float>(legX1, -0.30f, -0.76f), 0.055f, 0.055f, 0.008f);
        profile.AddBar(new Vector3D<float>(legX0, -0.66f, 0.64f), new Vector3D<float>(legX1, -0.66f, 0.64f), 0.055f, 0.055f, 0.008f);
        profile.AddBar(new Vector3D<float>(legX0, legCenterY, -0.76f), new Vector3D<float>(legX0, legCenterY, 0.64f), 0.055f, 0.055f, 0.008f);
        profile.AddBar(new Vector3D<float>(legX1, legCenterY, -0.76f), new Vector3D<float>(legX1, legCenterY, 0.64f), 0.055f, 0.055f, 0.008f);
        AddMeshPart("PLC bench frame", profile, Vector3D<float>.Zero, Aluminum, metallic: 0.82f, roughness: 0.32f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "bench-frame");

        var feet = new MeshBuilder();
        foreach (float lx in new[] { legX0, legX1 })
        {
            foreach (float lz in new[] { -0.76f, 0.64f })
                feet.AddCylinder(new Vector3D<float>(lx, FloorY + 0.014f, lz), 0.058f, 0.028f, 16, 0.004f);
        }
        AddMeshPart("PLC bench feet", feet, Vector3D<float>.Zero, Rubber, metallic: 0f, roughness: 0.88f,
            detail: SurfaceDetail.Rubber, role: "bench-feet");
    }

    private void BuildCylinder(PlcDeviceDocument device, float cx)
    {
        string id = device.Id!;
        float cy = CylinderBarrelY;
        Vector3D<float> origin = new(cx, 0f, 0f);

        // Painted mounting plate, saddles and rear clevis bracket.
        var painted = new MeshBuilder();
        painted.AddBox(V(0f, 0.025f, 0f), V(2.10f, 0.05f, 0.86f), 0.012f);
        painted.AddBox(V(-0.80f, 0.20f, 0.17f), V(0.12f, 0.30f, 0.055f), 0.010f);
        painted.AddBox(V(-0.80f, 0.20f, -0.17f), V(0.12f, 0.30f, 0.055f), 0.010f);
        painted.AddBox(V(-0.38f, 0.165f, 0f), V(0.10f, 0.23f, 0.34f), 0.012f);
        painted.AddBox(V(0.06f, 0.165f, 0f), V(0.10f, 0.23f, 0.34f), 0.012f);
        AddMeshPart($"Cylinder {id} base", painted, origin, DarkSteel, metallic: 0.55f, roughness: 0.50f,
            detail: SurfaceDetail.PaintedMetal, role: "cylinder-base", deviceId: id);

        // Anodized aluminium barrel, chamfered end caps and cushioning rings (lathe-turned).
        var alu = new MeshBuilder();
        alu.AddCylinder(Vector3D<float>.Zero, CylinderBarrelRadius, 0.84f, 28, 0.012f, MeshBuilder.Rigid(-0.20f, cy, 0f, rollDeg: -90f));
        alu.AddCylinder(Vector3D<float>.Zero, 0.19f, 0.09f, 28, 0.016f, MeshBuilder.Rigid(-0.675f, cy, 0f, rollDeg: -90f));
        alu.AddCylinder(Vector3D<float>.Zero, 0.19f, 0.09f, 28, 0.016f, MeshBuilder.Rigid(0.255f, cy, 0f, rollDeg: -90f));
        alu.AddCylinder(Vector3D<float>.Zero, 0.158f, 0.03f, 28, 0.006f, MeshBuilder.Rigid(-0.60f, cy, 0f, rollDeg: -90f));
        alu.AddCylinder(Vector3D<float>.Zero, 0.158f, 0.03f, 28, 0.006f, MeshBuilder.Rigid(0.20f, cy, 0f, rollDeg: -90f));
        AddMeshPart($"Cylinder {id} barrel", alu, origin, BarrelColor, metallic: 0.88f, roughness: 0.30f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "cylinder-barrel", deviceId: id);

        // Tie rods, hex nuts, clevis pin, base bolts and sensor bezels.
        var steel = new MeshBuilder();
        foreach (float dy in new[] { -0.125f, 0.125f })
        {
            foreach (float dz in new[] { -0.125f, 0.125f })
            {
                steel.AddCylinder(Vector3D<float>.Zero, 0.011f, 0.98f, 10, 0f, MeshBuilder.Rigid(-0.21f, cy + dy, dz, rollDeg: -90f));
                steel.AddCylinder(Vector3D<float>.Zero, 0.022f, 0.028f, 6, 0f, MeshBuilder.Rigid(-0.74f, cy + dy, dz, rollDeg: -90f));
                steel.AddCylinder(Vector3D<float>.Zero, 0.022f, 0.028f, 6, 0f, MeshBuilder.Rigid(0.32f, cy + dy, dz, rollDeg: -90f));
            }
        }
        steel.AddCylinder(Vector3D<float>.Zero, 0.032f, 0.44f, 16, 0.004f, MeshBuilder.Rigid(-0.80f, cy, 0f, pitchDeg: 90f));
        foreach (float bx in new[] { -0.98f, -0.62f, 0.62f, 0.97f })
        {
            foreach (float bz in new[] { -0.33f, 0.33f })
                steel.AddCylinder(new Vector3D<float>(bx, 0.062f, bz), 0.026f, 0.022f, 6, 0.003f);
        }
        foreach (float sx in new[] { -0.46f, 0.04f })
            steel.AddTorus(Vector3D<float>.Zero, 0.031f, 0.007f, 16, 8, MeshBuilder.Rigid(sx, cy, 0.218f, pitchDeg: 90f));
        AddMeshPart($"Cylinder {id} hardware", steel, origin, Steel, metallic: 0.78f, roughness: 0.36f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "cylinder-hardware", deviceId: id);

        // Brass push-in fittings on top of both end caps.
        var brass = new MeshBuilder();
        foreach (float fx in new[] { -0.675f, 0.255f })
        {
            brass.AddCylinder(new Vector3D<float>(fx, cy + 0.205f, 0.02f), 0.032f, 0.035f, 6, 0.004f);
            brass.AddCylinder(new Vector3D<float>(fx, cy + 0.24f, 0.02f), 0.022f, 0.05f, 14, 0.004f);
            brass.AddCylinder(Vector3D<float>.Zero, 0.022f, 0.055f, 14, 0.004f, MeshBuilder.Rigid(fx, cy + 0.26f, 0.05f, pitchDeg: 90f));
        }
        AddMeshPart($"Cylinder {id} fittings", brass, origin, Brass, metallic: 0.90f, roughness: 0.28f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 4f, role: "cylinder-fittings", deviceId: id);

        // Blue PU air hoses curving from the fittings back to the rear of the base.
        var hoses = new MeshBuilder();
        hoses.AddTubePath(new[]
        {
            V(-0.675f, cy + 0.255f, 0.03f), V(-0.675f, cy + 0.36f, 0.06f), V(-0.72f, cy + 0.42f, 0.15f),
            V(-0.88f, cy + 0.30f, 0.20f), V(-0.93f, 0.22f, 0.20f), V(-0.95f, 0.085f, 0.16f)
        }, 0.012f, 8);
        hoses.AddTubePath(new[]
        {
            V(0.255f, cy + 0.255f, 0.03f), V(0.255f, cy + 0.36f, 0.06f), V(0.20f, cy + 0.42f, 0.15f),
            V(-0.20f, cy + 0.475f, 0.22f), V(-0.80f, cy + 0.40f, 0.24f), V(-0.92f, 0.20f, 0.22f),
            V(-0.95f, 0.085f, 0.16f)
        }, 0.012f, 8);
        AddMeshPart($"Cylinder {id} hoses", hoses, origin, HoseBlue, metallic: 0.05f, roughness: 0.45f,
            role: "cylinder-hoses", deviceId: id);

        // Black reed-switch sensor bodies with cables running down to the base.
        var plastic = new MeshBuilder();
        foreach (float sx in new[] { -0.46f, 0.04f })
            plastic.AddBox(new Vector3D<float>(sx, cy, 0.19f), new Vector3D<float>(0.14f, 0.095f, 0.06f), 0.010f);
        plastic.AddTubePath(new[]
        {
            V(-0.46f, cy - 0.04f, 0.19f), V(-0.48f, 0.30f, 0.23f), V(-0.55f, 0.16f, 0.28f),
            V(-0.70f, 0.075f, 0.30f), V(-0.86f, 0.065f, 0.30f)
        }, 0.008f, 6);
        plastic.AddTubePath(new[]
        {
            V(0.04f, cy - 0.04f, 0.19f), V(0.02f, 0.30f, 0.23f), V(-0.12f, 0.14f, 0.28f),
            V(-0.35f, 0.07f, 0.30f), V(-0.55f, 0.065f, 0.30f)
        }, 0.008f, 6);
        AddMeshPart($"Cylinder {id} sensors", plastic, origin, SensorBodyColor, metallic: 0.05f, roughness: 0.50f,
            detail: SurfaceDetail.PaintedMetal, role: "cylinder-sensor-bodies", deviceId: id);

        SceneObjectViewModel retractedSensor = AddLedPart($"Cylinder {id} sensor retracted",
            new Vector3D<float>(cx - 0.46f, cy, 0.232f), SensorOff, 0.022f, "sensor-retracted", id);
        SceneObjectViewModel extendedSensor = AddLedPart($"Cylinder {id} sensor extended",
            new Vector3D<float>(cx + 0.04f, cy, 0.232f), SensorOff, 0.022f, "sensor-extended", id);

        // Sliding chrome piston rod (fixed length, rear end always hidden inside the barrel).
        var rodMesh = new MeshBuilder();
        rodMesh.AddCylinder(Vector3D<float>.Zero, 0.036f, RodLength, 20, 0.004f, MeshBuilder.Rigid(0, 0, 0, rollDeg: -90f));
        rodMesh.AddCylinder(Vector3D<float>.Zero, 0.055f, 0.03f, 6, 0.004f, MeshBuilder.Rigid(RodLength / 2f - 0.02f, 0f, 0f, rollDeg: -90f));
        SceneObjectViewModel rod = AddMeshPart($"Cylinder {id} rod", rodMesh,
            new Vector3D<float>(cx + CylinderRodFrontOffset - RodLength / 2f, cy, 0f), Chrome, metallic: 0.95f, roughness: 0.12f,
            role: "cylinder-rod", deviceId: id, dynamicTransform: true);

        // Amber anodized pusher plate with rear boss and raised front ribs.
        var pusherMesh = new MeshBuilder();
        pusherMesh.AddBox(Vector3D<float>.Zero, new Vector3D<float>(CylinderPusherThickness, 0.40f, 0.40f), 0.012f);
        pusherMesh.AddCylinder(Vector3D<float>.Zero, 0.07f, 0.03f, 20, 0.006f,
            MeshBuilder.Rigid(-CylinderPusherThickness / 2f - 0.012f, 0f, 0f, rollDeg: -90f));
        pusherMesh.AddBox(new Vector3D<float>(CylinderPusherThickness / 2f + 0.004f, 0f, 0f), new Vector3D<float>(0.008f, 0.30f, 0.05f), 0.003f);
        pusherMesh.AddBox(new Vector3D<float>(CylinderPusherThickness / 2f + 0.004f, 0f, 0.055f), new Vector3D<float>(0.008f, 0.05f, 0.29f), 0.003f);
        pusherMesh.AddBox(new Vector3D<float>(CylinderPusherThickness / 2f + 0.004f, 0f, -0.055f), new Vector3D<float>(0.008f, 0.05f, 0.29f), 0.003f);
        SceneObjectViewModel pusher = AddMeshPart($"Cylinder {id} pusher", pusherMesh,
            new Vector3D<float>(cx + CylinderRodFrontOffset + CylinderPusherThickness / 2f, cy, 0f), Amber, metallic: 0.55f,
            roughness: 0.38f, detail: SurfaceDetail.BrushedMetal, detailScale: 4f, role: "cylinder-pusher", deviceId: id,
            dynamicTransform: true);

        _cylinders.Add(new CylinderVisual
        {
            DeviceId = id,
            RetractedInput = device.RetractedInput,
            ExtendedInput = device.ExtendedInput,
            SlotX = cx,
            Rod = rod,
            Pusher = pusher,
            RetractedSensor = retractedSensor,
            ExtendedSensor = extendedSensor
        });
    }

    private void BuildVisionStation(PlcDeviceDocument device, float cx)
    {
        string id = device.Id!;
        float camX = 0.02f;
        Vector3D<float> origin = new(cx, 0f, 0f);

        var painted = new MeshBuilder();
        painted.AddBox(V(0f, 0.0225f, 0f), V(1.06f, 0.045f, 0.78f), 0.010f);
        painted.AddBox(V(-0.40f, 0.06f, 0f), V(0.17f, 0.03f, 0.17f), 0.008f);
        painted.AddBox(V(-0.335f, 1.14f, 0f), V(0.10f, 0.06f, 0.075f), 0.008f);
        painted.AddBox(V(-0.40f, 1.185f, 0f), V(0.105f, 0.045f, 0.105f), 0.008f);
        AddMeshPart($"Vision {id} base", painted, origin, DarkSteel, metallic: 0.55f, roughness: 0.50f,
            detail: SurfaceDetail.PaintedMetal, role: "vision-base", deviceId: id);

        // Brushed aluminium T-slot post, arm, fixture plate and lathe-turned lens barrel.
        var alu = new MeshBuilder();
        alu.AddBox(V(-0.40f, 0.63f, 0f), V(0.09f, 1.13f, 0.09f), 0.014f);
        alu.AddBox(V(-0.19f, 1.235f, 0f), V(0.52f, 0.085f, 0.09f), 0.012f);
        alu.AddBox(V(camX, 0.06f, 0f), V(0.36f, 0.03f, 0.36f), 0.008f);
        alu.AddLathe(new[]
        {
            (0.0f, 0.905f), (0.092f, 0.905f), (0.092f, 0.885f), (0.072f, 0.878f), (0.072f, 0.84f),
            (0.082f, 0.836f), (0.082f, 0.826f), (0.066f, 0.822f)
        }, 28, MeshBuilder.Rigid(camX, 0f, 0f));
        AddMeshPart($"Vision {id} post and arm", alu, origin, Aluminum, metallic: 0.82f, roughness: 0.32f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "vision-post", deviceId: id);

        // Camera housing (chamfered body, lens bezel plate, rear connector).
        var cam = new MeshBuilder();
        cam.AddBox(V(camX, 1.075f, 0f), V(0.28f, 0.26f, 0.28f), 0.024f);
        cam.AddBox(V(camX, 0.935f, 0f), V(0.21f, 0.02f, 0.21f), 0.008f);
        cam.AddBox(V(camX - 0.16f, 1.075f, 0f), V(0.05f, 0.09f, 0.12f), 0.008f);
        AddMeshPart($"Vision {id} camera", cam, origin, CameraDark, metallic: 0.35f, roughness: 0.42f,
            detail: SurfaceDetail.PaintedMetal, role: "vision-camera", deviceId: id);

        var glass = new MeshBuilder();
        glass.AddCylinder(Vector3D<float>.Zero, 0.058f, 0.012f, 24, 0.004f);
        AddMeshPart($"Vision {id} lens glass", glass, new Vector3D<float>(cx + camX, 0.815f, 0f), LensGlass,
            metallic: 0.85f, roughness: 0.06f, role: "vision-lens", deviceId: id);

        // Always-on LED ring light around the lens.
        var ring = new MeshBuilder();
        ring.AddTorus(new Vector3D<float>(cx + camX, 0.86f, 0f), 0.105f, 0.016f, 32, 8);
        AddMeshPart($"Vision {id} ring light", ring, Vector3D<float>.Zero, RingLightColor, metallic: 0.10f, roughness: 0.35f,
            emissiveIntensity: 0.9f, role: "vision-ring", deviceId: id);

        // Steel hardware: post bolts, clamp knob, beacon pole and base.
        var steel = new MeshBuilder();
        foreach (float bx in new[] { -0.49f, -0.31f })
        {
            foreach (float bz in new[] { -0.31f, 0.31f })
                steel.AddCylinder(new Vector3D<float>(bx, 0.055f, bz), 0.024f, 0.022f, 6, 0.003f);
        }
        steel.AddCylinder(Vector3D<float>.Zero, 0.03f, 0.07f, 12, 0.005f, MeshBuilder.Rigid(-0.40f, 1.235f, 0.085f, pitchDeg: 90f));
        steel.AddCylinder(new Vector3D<float>(-0.40f, 1.315f, 0f), 0.012f, 0.19f, 10, 0f);
        steel.AddCylinder(new Vector3D<float>(-0.40f, 1.40f, 0f), 0.072f, 0.024f, 20, 0.006f);
        AddMeshPart($"Vision {id} hardware", steel, origin, Steel, metallic: 0.78f, roughness: 0.36f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "vision-hardware", deviceId: id);

        // Black camera cable routed along the arm and down the post.
        var cable = new MeshBuilder();
        cable.AddTubePath(new[]
        {
            V(camX - 0.18f, 1.075f, 0.04f), V(camX - 0.26f, 1.11f, 0.085f), V(-0.34f, 1.20f, 0.085f),
            V(-0.435f, 1.10f, 0.075f), V(-0.455f, 0.75f, 0.07f), V(-0.455f, 0.22f, 0.08f),
            V(-0.47f, 0.075f, 0.10f)
        }, 0.011f, 7);
        AddMeshPart($"Vision {id} cable", cable, origin, Rubber, metallic: 0f, roughness: 0.85f,
            detail: SurfaceDetail.Rubber, role: "vision-cable", deviceId: id);

        // Inspection light cone (only visible while BUSY), light-offset lathe cone.
        var beamMesh = new MeshBuilder();
        beamMesh.AddLathe(new[] { (0.305f, -0.2475f), (0.04f, 0.2475f) }, 32);
        SceneObjectViewModel beam = AddMeshPart($"Vision {id} beam", beamMesh, new Vector3D<float>(cx + camX, 0.5675f, 0f),
            BeamCyan, metallic: 0f, roughness: 0.40f, emissiveIntensity: 1.4f, role: "vision-beam", deviceId: id);
        beam.SceneObject.Active = false;

        // Beacon dome on the post tip.
        var beaconMesh = new MeshBuilder();
        beaconMesh.AddSphere(Vector3D<float>.Zero, 0.058f, 20, 12);
        beaconMesh.AddCylinder(new Vector3D<float>(0f, -0.036f, 0f), 0.066f, 0.03f, 20, 0.004f);
        SceneObjectViewModel beacon = AddMeshPart($"Vision {id} beacon", beaconMesh, new Vector3D<float>(cx - 0.40f, 1.425f, 0f),
            BeaconIdle, metallic: 0.05f, roughness: 0.35f, role: "vision-beacon", deviceId: id);

        // Machined workpiece on the fixture plate (chamfered block with a raised boss).
        var partMesh = new MeshBuilder();
        partMesh.AddBox(Vector3D<float>.Zero, V(0.24f, 0.20f, 0.24f), 0.018f);
        partMesh.AddCylinder(new Vector3D<float>(0f, 0.115f, 0f), 0.065f, 0.032f, 24, 0.006f);
        SceneObjectViewModel part = AddMeshPart($"Vision {id} part", partMesh, new Vector3D<float>(cx + camX, 0.175f, 0f),
            PartNeutral, metallic: 0.55f, roughness: 0.34f, detail: SurfaceDetail.BrushedMetal, detailScale: 5f,
            role: "vision-part", deviceId: id);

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
        Vector3D<float> origin = new(cx, 0f, 0f);

        // Brushed aluminium side beams, cross members, rollers, shafts, guide rails and legs.
        var alu = new MeshBuilder();
        foreach (float z in new[] { -0.36f, 0.36f })
            alu.AddBox(V(0f, 0.27f, z), V(2.96f, 0.14f, 0.06f), 0.010f);
        foreach (float x in new[] { -1.30f, 0f, 1.30f })
            alu.AddBox(V(x, 0.215f, 0f), V(0.06f, 0.06f, 0.70f), 0.008f);
        foreach (float rx in new[] { -1.43f, 1.43f })
        {
            alu.AddCylinder(Vector3D<float>.Zero, 0.055f, 0.60f, 24, 0.008f, MeshBuilder.Rigid(rx, 0.335f, 0f, pitchDeg: 90f));
            alu.AddCylinder(Vector3D<float>.Zero, 0.018f, 0.74f, 12, 0f, MeshBuilder.Rigid(rx, 0.335f, 0f, pitchDeg: 90f));
        }
        foreach (float z in new[] { -0.315f, 0.315f })
            alu.AddBox(V(0f, 0.395f, z), V(2.6f, 0.035f, 0.012f), 0.004f);
        foreach (float lx in new[] { -1.25f, 1.25f })
        {
            foreach (float lz in new[] { -0.31f, 0.31f })
                alu.AddBox(V(lx, 0.1025f, lz), V(0.06f, 0.205f, 0.06f), 0.010f);
        }
        AddMeshPart($"Conveyor {id} frame", alu, origin, Aluminum, metallic: 0.82f, roughness: 0.32f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "conveyor-frame", deviceId: id);

        // Painted end caps, foot flanges, gearbox, photo-eye head and reflector post.
        var painted = new MeshBuilder();
        foreach (float ex in new[] { -1.50f, 1.50f })
            painted.AddBox(V(ex, 0.27f, 0f), V(0.05f, 0.17f, 0.80f), 0.010f);
        foreach (float lx in new[] { -1.25f, 1.25f })
        {
            foreach (float lz in new[] { -0.31f, 0.31f })
                painted.AddBox(V(lx, 0.010f, lz), V(0.14f, 0.02f, 0.14f), 0.006f);
        }
        painted.AddBox(V(1.08f, 0.115f, -0.24f), V(0.20f, 0.17f, 0.18f), 0.016f);
        painted.AddBox(V(-1.30f, 0.395f, 0.405f), V(0.032f, 0.11f, 0.032f), 0.006f);
        painted.AddBox(V(-1.30f, 0.46f, 0.405f), V(0.075f, 0.09f, 0.055f), 0.010f);
        painted.AddBox(V(-1.30f, 0.395f, -0.405f), V(0.032f, 0.11f, 0.032f), 0.006f);
        painted.AddBox(V(-1.30f, 0.46f, -0.405f), V(0.075f, 0.09f, 0.02f), 0.008f);
        painted.AddTorus(Vector3D<float>.Zero, 0.036f, 0.008f, 18, 8, MeshBuilder.Rigid(-1.42f, 0.27f, 0.392f, pitchDeg: 90f));
        AddMeshPart($"Conveyor {id} body", painted, origin, DarkSteel, metallic: 0.50f, roughness: 0.50f,
            detail: SurfaceDetail.PaintedMetal, role: "conveyor-body", deviceId: id);

        // Rubber belt with beveled edges.
        var belt = new MeshBuilder();
        belt.AddBox(V(0f, 0.345f, 0f), V(2.88f, 0.03f, 0.60f), 0.012f);
        AddMeshPart($"Conveyor {id} belt", belt, origin, Rubber, metallic: 0f, roughness: 0.88f,
            detail: SurfaceDetail.Rubber, detailScale: 2f, role: "conveyor-belt", deviceId: id);

        // Motor with cooling fins under the bed.
        var motor = new MeshBuilder();
        motor.AddCylinder(Vector3D<float>.Zero, 0.065f, 0.22f, 20, 0.012f, MeshBuilder.Rigid(0.88f, 0.115f, -0.24f, rollDeg: -90f));
        for (int i = 0; i < 6; i++)
            motor.AddCylinder(Vector3D<float>.Zero, 0.071f, 0.008f, 20, 0f, MeshBuilder.Rigid(0.80f + i * 0.032f, 0.115f, -0.24f, rollDeg: -90f));
        AddMeshPart($"Conveyor {id} motor", motor, origin, Aluminum, metallic: 0.82f, roughness: 0.33f,
            detail: SurfaceDetail.BrushedMetal, detailScale: 3f, role: "conveyor-motor", deviceId: id);

        // Black motor and sensor cables.
        var cable = new MeshBuilder();
        cable.AddTubePath(new[]
        {
            V(0.78f, 0.115f, -0.33f), V(0.70f, 0.06f, -0.38f), V(0.40f, 0.03f, -0.40f), V(-0.20f, 0.03f, -0.40f)
        }, 0.011f, 7);
        cable.AddTubePath(new[]
        {
            V(-1.30f, 0.42f, 0.43f), V(-1.33f, 0.34f, 0.40f), V(-1.36f, 0.24f, 0.39f), V(-1.38f, 0.08f, 0.37f)
        }, 0.008f, 6);
        AddMeshPart($"Conveyor {id} cable", cable, origin, Rubber, metallic: 0f, roughness: 0.85f,
            detail: SurfaceDetail.Rubber, role: "conveyor-cable", deviceId: id);

        SceneObjectViewModel indicator = AddLedPart($"Conveyor {id} lamp",
            new Vector3D<float>(cx - 1.42f, 0.27f, 0.402f), LampOff, 0.032f, "conveyor-lamp", id);

        var parts = new SceneObjectViewModel[ConveyorPartCount];
        var tapes = new SceneObjectViewModel[ConveyorPartCount];
        for (int i = 0; i < parts.Length; i++)
        {
            var carton = new MeshBuilder();
            carton.AddBox(Vector3D<float>.Zero, V(0.24f, 0.20f, 0.24f), 0.012f);
            parts[i] = AddMeshPart($"Conveyor {id} part {i + 1}", carton,
                new Vector3D<float>(cx + ConveyorStartX, ConveyorPartY, 0f), CartonColor, metallic: 0f, roughness: 0.82f,
                detail: SurfaceDetail.Cardboard, detailScale: 3f, role: "conveyor-part", deviceId: id, dynamicTransform: true);
            parts[i].SceneObject.Active = false;

            var tape = new MeshBuilder();
            tape.AddBox(Vector3D<float>.Zero, V(0.246f, 0.004f, 0.055f), 0.0015f);
            tapes[i] = AddMeshPart($"Conveyor {id} tape {i + 1}", tape,
                new Vector3D<float>(cx + ConveyorStartX, ConveyorPartY + CartonTapeOffsetY, 0f), TapeColor, metallic: 0f,
                roughness: 0.55f, role: "conveyor-tape", deviceId: id, dynamicTransform: true);
            tapes[i].SceneObject.Active = false;
        }

        _conveyors.Add(new ConveyorVisual
        {
            DeviceId = id,
            SlotX = cx,
            SpacingMs = device.ResolvedSpacingMs,
            Parts = parts,
            Tapes = tapes,
            Indicator = indicator
        });
    }

    private void BuildCabinet(float x, float z, IReadOnlyList<string> lampAddresses)
    {
        float frontZ = z + 0.17f;

        // Light grey enclosure body and slightly raised door with chamfered edges.
        var body = new MeshBuilder();
        body.AddBox(Vector3D<float>.Zero, V(0.52f, 0.98f, 0.34f), 0.022f, MeshBuilder.Rigid(x, 0.505f, z));
        body.AddBox(Vector3D<float>.Zero, V(0.43f, 0.86f, 0.022f), 0.010f, MeshBuilder.Rigid(x, 0.505f, frontZ + 0.012f));
        AddMeshPart("PLC control cabinet", body, Vector3D<float>.Zero, CabinetColor, metallic: 0.35f, roughness: 0.48f,
            detail: SurfaceDetail.PaintedMetal, role: "cabinet");

        // Hinges, handle, ventilation louvres, feet and lamp bezels.
        var dark = new MeshBuilder();
        foreach (float hy in new[] { 0.25f, 0.76f })
            dark.AddCylinder(new Vector3D<float>(x - 0.218f, hy, frontZ + 0.022f), 0.012f, 0.075f, 12, 0.002f);
        dark.AddBox(new Vector3D<float>(x + 0.175f, 0.56f, frontZ + 0.034f), new Vector3D<float>(0.022f, 0.12f, 0.022f), 0.006f);
        dark.AddBox(new Vector3D<float>(x + 0.175f, 0.56f, frontZ + 0.052f), new Vector3D<float>(0.014f, 0.07f, 0.02f), 0.004f);
        for (int i = 0; i < 5; i++)
            dark.AddBox(new Vector3D<float>(x, 0.135f + i * 0.03f, frontZ + 0.026f), new Vector3D<float>(0.28f, 0.012f, 0.008f), 0.002f);
        foreach (float fx in new[] { x - 0.20f, x + 0.20f })
        {
            foreach (float fz in new[] { z - 0.11f, z + 0.11f })
                dark.AddCylinder(new Vector3D<float>(fx, 0.0075f, fz), 0.032f, 0.015f, 12, 0.003f);
        }
        for (int i = 0; i < lampAddresses.Count; i++)
        {
            float ly = 0.86f - i * 0.105f;
            dark.AddTorus(Vector3D<float>.Zero, 0.042f, 0.008f, 20, 8, MeshBuilder.Rigid(x, ly, frontZ + 0.025f, pitchDeg: 90f));
        }
        AddMeshPart("PLC cabinet hardware", dark, Vector3D<float>.Zero, DarkSteel, metallic: 0.60f, roughness: 0.42f,
            detail: SurfaceDetail.PaintedMetal, role: "cabinet-hardware");

        // Yellow warning label on the door.
        var label = new MeshBuilder();
        label.AddBox(Vector3D<float>.Zero, V(0.075f, 0.075f, 0.005f), 0.002f,
            MeshBuilder.Rigid(x - 0.14f, 0.87f, frontZ + 0.025f, rollDeg: 45f));
        AddMeshPart("PLC cabinet label", label, Vector3D<float>.Zero, LabelYellow, metallic: 0.15f, roughness: 0.50f,
            role: "cabinet-label");

        for (int i = 0; i < lampAddresses.Count; i++)
        {
            float ly = 0.86f - i * 0.105f;
            SceneObjectViewModel lamp = AddLedPart($"PLC output {lampAddresses[i]}",
                new Vector3D<float>(x, ly, frontZ + 0.036f), LampOff, 0.034f, "output-lamp", deviceId: null);
            _lamps.Add(new LampVisual { Address = lampAddresses[i], Lamp = lamp });
        }
    }

    // ---- Mesh / material helpers -----------------------------------------------------------------------------------

    private SceneObjectViewModel AddLedPart(string name, Vector3D<float> position, Vector4D<float> albedo, float radius,
        string role, string? deviceId)
    {
        var mb = new MeshBuilder();
        mb.AddSphere(Vector3D<float>.Zero, radius, 14, 10);
        mb.AddCylinder(Vector3D<float>.Zero, radius * 1.18f, 0.016f, 14, 0.003f,
            MeshBuilder.Rigid(0f, 0f, -radius * 0.55f, pitchDeg: 90f));
        return AddMeshPart(name, mb, position, albedo, metallic: 0f, roughness: 0.35f, role: role, deviceId: deviceId);
    }

    private SceneObjectViewModel AddMeshPart(string name, MeshBuilder builder, Vector3D<float> position, Vector4D<float> albedo,
        float metallic = 0.3f, float roughness = 0.5f, SurfaceDetail detail = SurfaceDetail.None, float detailScale = 1f,
        float emissiveIntensity = 0f, string? role = null, string? deviceId = null, bool dynamicTransform = false)
    {
        MeshData mesh = builder.Build();
        var material = new Material
        {
            Name = "Plc_" + (role ?? "part"),
            Albedo = albedo,
            Metallic = metallic,
            Roughness = roughness,
            Detail = detail,
            DetailScale = detailScale,
            Emissive = emissiveIntensity > 0f ? new Vector3D<float>(albedo.X, albedo.Y, albedo.Z) : Vector3D<float>.Zero,
            EmissiveIntensity = emissiveIntensity
        };
        var sceneObject = new SceneObject
        {
            Name = name,
            MeshBlueprint = mesh,
            Material = material
        };
        sceneObject.Transform.Position = position;
        if (dynamicTransform)
            sceneObject.SetCustomProperty(DynamicTransformMarker, "1");
        if (role != null)
            sceneObject.SetCustomProperty(PlcRoleProperty, role);
        if (deviceId != null)
            sceneObject.SetCustomProperty(PlcDeviceIdProperty, deviceId);
        var vm = new SceneObjectViewModel(sceneObject);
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

    private static Vector3D<float> V(float x, float y, float z) => new(x, y, z);
}
