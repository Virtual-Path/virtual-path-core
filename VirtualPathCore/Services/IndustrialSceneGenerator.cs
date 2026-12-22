using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public enum IndustrialSceneType
{
    InspectionLine,
    BinPicking,
    Palletizing,
    Assembly,
    Measurement,
    SurfaceDefect
}

public sealed class IndustrialSceneOptions
{
    public IndustrialSceneType SceneType { get; set; } = IndustrialSceneType.InspectionLine;
    public int Seed { get; set; } = 42;
    public int WorkpieceCount { get; set; } = 8;
    public bool IncludeDefects { get; set; } = true;
    /// <summary>Attach the scene type's looping preset animation to <see cref="SceneService.Animation"/>.</summary>
    public bool IncludeAnimation { get; set; } = true;
}

public sealed record SceneCameraPreset(Vector3D<float> Target, float Distance, float PitchDegrees, float YawDegrees, float FovDegrees);

/// <summary>Procedural industrial 3D scenes for virtual-camera / machine-vision testing.</summary>
public static partial class IndustrialSceneGenerator
{
    // ---------- material palette ----------

    private readonly record struct Mat(float R, float G, float B, float Metallic, float Roughness,
        SurfaceDetail Detail = SurfaceDetail.None, float DetailScale = 1f, float EmissiveIntensity = 0f);

    // Albedo values are sRGB; the PBR shader linearises them, lights with GGX and
    // tone-maps with ACES. Metallic / roughness follow a metallic-roughness workflow.
    private static readonly Mat FloorEpoxy = new(0.19f, 0.21f, 0.24f, 0.02f, 0.44f, SurfaceDetail.EpoxyFloor, 1f);
    private static readonly Mat FloorLine = new(0.95f, 0.72f, 0.10f, 0.02f, 0.50f, SurfaceDetail.PaintedMetal, 1.6f);
    private static readonly Mat HazardDark = new(0.12f, 0.12f, 0.13f, 0.02f, 0.68f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat SteelLight = new(0.72f, 0.75f, 0.78f, 0.94f, 0.24f, SurfaceDetail.BrushedMetal, 2.4f);
    private static readonly Mat SteelPolished = new(0.76f, 0.78f, 0.81f, 0.98f, 0.14f, SurfaceDetail.BrushedMetal, 3.2f);
    private static readonly Mat PlateSteel = new(0.64f, 0.67f, 0.70f, 0.92f, 0.28f, SurfaceDetail.BrushedMetal, 2.0f);
    private static readonly Mat SteelMid = new(0.58f, 0.61f, 0.65f, 0.90f, 0.32f, SurfaceDetail.BrushedMetal, 2.2f);
    private static readonly Mat SteelDark = new(0.30f, 0.32f, 0.36f, 0.86f, 0.36f, SurfaceDetail.BrushedMetal, 2.0f);
    private static readonly Mat Aluminum = new(0.86f, 0.88f, 0.90f, 0.96f, 0.20f, SurfaceDetail.BrushedMetal, 3.0f);
    private static readonly Mat Anodized = new(0.34f, 0.38f, 0.44f, 0.88f, 0.28f, SurfaceDetail.BrushedMetal, 2.5f);
    private static readonly Mat MachineBlue = new(0.10f, 0.28f, 0.54f, 0.04f, 0.34f, SurfaceDetail.PaintedMetal, 1.4f);
    private static readonly Mat MachineGrey = new(0.46f, 0.49f, 0.53f, 0.05f, 0.40f, SurfaceDetail.PaintedMetal, 1.4f);
    private static readonly Mat SafetyYellow = new(0.93f, 0.69f, 0.08f, 0.02f, 0.36f, SurfaceDetail.PaintedMetal, 1.6f);
    private static readonly Mat SafetyOrange = new(0.91f, 0.34f, 0.05f, 0.02f, 0.34f, SurfaceDetail.PaintedMetal, 1.6f);
    private static readonly Mat Rubber = new(0.10f, 0.10f, 0.11f, 0.0f, 0.78f, SurfaceDetail.Rubber, 3.0f);
    private static readonly Mat Belt = new(0.11f, 0.11f, 0.12f, 0.0f, 0.62f, SurfaceDetail.Rubber, 2.2f);
    private static readonly Mat Brass = new(0.90f, 0.68f, 0.26f, 0.96f, 0.22f, SurfaceDetail.BrushedMetal, 3.0f);
    private static readonly Mat Copper = new(0.90f, 0.48f, 0.26f, 0.96f, 0.26f, SurfaceDetail.BrushedMetal, 3.0f);
    private static readonly Mat Red = new(0.74f, 0.11f, 0.09f, 0.03f, 0.36f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat RedDark = new(0.46f, 0.09f, 0.07f, 0.03f, 0.44f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat Green = new(0.10f, 0.52f, 0.22f, 0.03f, 0.36f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat Blue = new(0.10f, 0.35f, 0.72f, 0.03f, 0.34f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat BlueAnodized = new(0.14f, 0.38f, 0.82f, 0.86f, 0.28f, SurfaceDetail.BrushedMetal, 2.4f);
    private static readonly Mat White = new(0.90f, 0.91f, 0.92f, 0.02f, 0.48f, SurfaceDetail.PaintedMetal, 1.4f);
    private static readonly Mat LabelWhite = new(0.93f, 0.93f, 0.90f, 0.0f, 0.72f, SurfaceDetail.Cardboard, 2.5f);
    private static readonly Mat PanelGrey = new(0.70f, 0.72f, 0.75f, 0.04f, 0.42f, SurfaceDetail.PaintedMetal, 1.2f);
    private static readonly Mat CartonBrown = new(0.68f, 0.51f, 0.33f, 0.0f, 0.88f, SurfaceDetail.Cardboard, 2.0f);
    private static readonly Mat CartonBlue = new(0.24f, 0.44f, 0.70f, 0.0f, 0.84f, SurfaceDetail.Cardboard, 2.0f);
    private static readonly Mat CartonWhite = new(0.82f, 0.80f, 0.76f, 0.0f, 0.86f, SurfaceDetail.Cardboard, 2.0f);
    private static readonly Mat CartonDamaged = new(0.74f, 0.23f, 0.18f, 0.0f, 0.86f, SurfaceDetail.Cardboard, 2.0f);
    private static readonly Mat Tape = new(0.84f, 0.70f, 0.45f, 0.02f, 0.30f, SurfaceDetail.PaintedMetal, 2.5f);
    private static readonly Mat Wood = new(0.62f, 0.45f, 0.27f, 0.0f, 0.82f, SurfaceDetail.Wood, 1.8f);
    private static readonly Mat Granite = new(0.15f, 0.16f, 0.18f, 0.04f, 0.26f, SurfaceDetail.Concrete, 1.2f);
    private static readonly Mat WallGrey = new(0.40f, 0.42f, 0.45f, 0.02f, 0.84f, SurfaceDetail.Concrete, 0.7f);
    private static readonly Mat WallBlue = new(0.20f, 0.27f, 0.36f, 0.03f, 0.62f, SurfaceDetail.PaintedMetal, 1.0f);
    private static readonly Mat GlassDark = new(0.10f, 0.17f, 0.28f, 0.20f, 0.06f, SurfaceDetail.WindowGlass, 1f, 1.4f);
    private static readonly Mat BlackScreen = new(0.05f, 0.08f, 0.12f, 0.20f, 0.10f, SurfaceDetail.Screen, 1f, 0.55f);
    private static readonly Mat LampLit = new(1.0f, 0.94f, 0.78f, 0.0f, 0.30f, SurfaceDetail.None, 1f, 3.2f);
    private static readonly Mat BeaconRed = new(1.0f, 0.08f, 0.04f, 0.0f, 0.25f, SurfaceDetail.None, 1f, 1.9f);
    private static readonly Mat BeaconAmber = new(1.0f, 0.52f, 0.03f, 0.0f, 0.25f, SurfaceDetail.None, 1f, 1.9f);
    private static readonly Mat BeaconGreen = new(0.08f, 0.85f, 0.20f, 0.0f, 0.25f, SurfaceDetail.None, 1f, 1.7f);
    private static readonly Mat ScratchDark = new(0.10f, 0.10f, 0.12f, 0.15f, 0.48f, SurfaceDetail.PaintedMetal, 1.5f);
    private static readonly Mat StainBrown = new(0.28f, 0.19f, 0.11f, 0.0f, 0.82f, SurfaceDetail.Concrete, 1.0f);

    // ---------- public API ----------

    public static SceneCameraPreset GetCameraPreset(IndustrialSceneType type) => type switch
    {
        IndustrialSceneType.InspectionLine => new(new Vector3D<float>(0f, 0.92f, 0.20f), 8.0f, -15f, 90f, 46f),
        IndustrialSceneType.BinPicking => new(new Vector3D<float>(0f, 0.36f, 0.0f), 3.05f, -40f, 90f, 46f),
        IndustrialSceneType.Palletizing => new(new Vector3D<float>(0f, 0.75f, 0.25f), 5.2f, -22f, 90f, 46f),
        IndustrialSceneType.Assembly => new(new Vector3D<float>(0f, 0.22f, 0.0f), 2.15f, -34f, 90f, 44f),
        IndustrialSceneType.Measurement => new(new Vector3D<float>(0f, 0.99f, 0.02f), 2.5f, -30f, 90f, 45f),
        IndustrialSceneType.SurfaceDefect => new(new Vector3D<float>(0f, 0.42f, 0.02f), 2.15f, -40f, 90f, 45f),
        _ => new(new Vector3D<float>(0f, 0.5f, 0f), 5f, -20f, 90f, 45f)
    };

    public static void Build(SceneService scene, IndustrialSceneOptions? options = null)
    {
        if (scene == null) throw new ArgumentNullException(nameof(scene));
        options ??= new IndustrialSceneOptions();
        scene.Animation = null;
        scene.Clear();
        var rng = new Random(options.Seed);
        switch (options.SceneType)
        {
            case IndustrialSceneType.InspectionLine:
                BuildInspectionLine(scene, options, rng);
                break;
            case IndustrialSceneType.BinPicking:
                BuildBinPicking(scene, options, rng);
                break;
            case IndustrialSceneType.Palletizing:
                BuildPalletizing(scene, options, rng);
                break;
            case IndustrialSceneType.Assembly:
                BuildAssembly(scene, options);
                break;
            case IndustrialSceneType.Measurement:
                BuildMeasurement(scene, options);
                break;
            case IndustrialSceneType.SurfaceDefect:
                BuildSurfaceDefect(scene, options, rng);
                break;
        }
        ApplyLighting(scene, options.SceneType);
        if (options.IncludeAnimation)
            ApplyPresetAnimation(scene, options.SceneType);
    }

    /// <summary>
    /// Studio-style factory lighting rig for generated scenes: a warm shadow-casting key
    /// light plus two overhead fill lights (cool and warm) scaled to the stage bounds.
    /// Stored on the scene lighting data rather than as scene objects so the object list
    /// and scene statistics stay mesh-only.
    /// </summary>
    private static void ApplyLighting(SceneService scene, IndustrialSceneType type)
    {
        bool closeUp = type is IndustrialSceneType.BinPicking or IndustrialSceneType.Assembly
            or IndustrialSceneType.Measurement or IndustrialSceneType.SurfaceDefect;
        var lighting = scene.Scene.Lighting;
        lighting.Ambient.Intensity = closeUp ? 0.58f : 0.42f;
        lighting.Ambient.Color = new Vector3D<float>(0.5f, 0.55f, 0.65f);
        lighting.DirectionalLight = new DirectionalLight
        {
            Name = "Factory Key",
            Enabled = true,
            Direction = closeUp
                ? Vector3D.Normalize(new Vector3D<float>(0.58f, -0.62f, -0.42f))
                : ShadowMapMath.DefaultDirection,
            Color = new Vector3D<float>(1.0f, 0.88f, 0.72f),
            Intensity = closeUp ? 4.0f : 4.4f,
            CastShadows = true,
            ShadowStrength = closeUp ? 0.88f : 0.96f
        };

        lighting.PointLights.Clear();
        lighting.SpotLights.Clear();
        var bounds = ShadowMapMath.ComputeBounds(scene.Scene.Objects);
        Vector3D<float> center = bounds is { } b ? (b.Min + b.Max) * 0.5f : new Vector3D<float>(0f, 1f, 0f);
        Vector3D<float> size = bounds is { } b2 ? b2.Max - b2.Min : new Vector3D<float>(8f, 3f, 6f);
        float span = Math.Clamp(MathF.Max(size.X, size.Z), 2.5f, 10f);
        float side = span * (closeUp ? 0.34f : 0.30f);
        float frontZ = center.Z - span * (closeUp ? 0.24f : 0.16f);
        float height = center.Y + MathF.Min(size.Y * 0.35f, 1.2f) + 0.5f;

        lighting.PointLights.Add(new PointLight
        {
            Name = "Front Fill Cool",
            Position = new Vector3D<float>(center.X - side, height, frontZ),
            Color = new Vector3D<float>(0.72f, 0.84f, 1.0f),
            Intensity = closeUp ? 3.2f : 2.2f,
            Constant = 1f,
            Linear = 0.09f,
            Quadratic = 0.032f,
            Distance = 30f
        });
        lighting.PointLights.Add(new PointLight
        {
            Name = "Front Fill Warm",
            Position = new Vector3D<float>(center.X + side, height * 0.96f, frontZ),
            Color = new Vector3D<float>(1.0f, 0.78f, 0.56f),
            Intensity = closeUp ? 2.5f : 1.7f,
            Constant = 1f,
            Linear = 0.09f,
            Quadratic = 0.032f,
            Distance = 30f
        });
    }

    // ---------- object helpers ----------

    private static SceneObjectViewModel MakePart(string name, MeshBuilder mb, Mat mat,
        float x = 0f, float y = 0f, float z = 0f, float rotX = 0f, float rotY = 0f, float rotZ = 0f)
    {
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = mb.Build(),
            Material = new Material
            {
                Albedo = new Vector4D<float>(mat.R, mat.G, mat.B, 1f),
                Metallic = mat.Metallic,
                Roughness = mat.Roughness,
                Emissive = new Vector3D<float>(mat.R, mat.G, mat.B),
                EmissiveIntensity = mat.EmissiveIntensity,
                Detail = mat.Detail,
                DetailScale = mat.DetailScale
            }
        };
        obj.Transform.Position = new Vector3D<float>(x, y, z);
        if (rotX != 0f || rotY != 0f || rotZ != 0f)
        {
            const float d2r = MathF.PI / 180f;
            obj.Transform.Rotation = Quaternion<float>.CreateFromYawPitchRoll(rotY * d2r, rotX * d2r, rotZ * d2r);
        }
        return new SceneObjectViewModel(obj);
    }

    private static SceneObjectViewModel AddPart(SceneService s, string name, MeshBuilder mb, Mat mat,
        float x = 0f, float y = 0f, float z = 0f, float rotX = 0f, float rotY = 0f, float rotZ = 0f)
        => s.AddExisting(MakePart(name, mb, mat, x, y, z, rotX, rotY, rotZ));

    private static SceneObjectViewModel AddChild(SceneService s, SceneObjectViewModel parent, string name, MeshBuilder mb, Mat mat,
        float x = 0f, float y = 0f, float z = 0f, float rotX = 0f, float rotY = 0f, float rotZ = 0f)
    {
        var child = MakePart(name, mb, mat, x, y, z, rotX, rotY, rotZ);
        parent.AddChildViewModel(child);
        s.SubscribeTo(parent);
        return child;
    }

    /// <summary>Add a cylinder whose axis runs along Z.</summary>
    private static void AddCylZ(MeshBuilder mb, float x, float y, float z, float radius, float height, int segments = 20, float bevel = 0f)
        => mb.AddCylinder(Vector3D<float>.Zero, radius, height, segments, bevel, MeshBuilder.Rigid(x, y, z, pitchDeg: 90f));

    /// <summary>Add a cylinder whose axis runs along X.</summary>
    private static void AddCylX(MeshBuilder mb, float x, float y, float z, float radius, float height, int segments = 20, float bevel = 0f)
        => mb.AddCylinder(Vector3D<float>.Zero, radius, height, segments, bevel, MeshBuilder.Rigid(x, y, z, rollDeg: -90f));

    private static Vector3D<float> V(float x, float y, float z) => new(x, y, z);

    // ---------- shared environment props ----------

    private static void BuildFloor(SceneService s, float width, float depth, bool aisleLines = true, float lineZ = 1.7f)
    {
        var floor = new MeshBuilder();
        floor.AddBox(V(0, -0.06f, 0), V(width, 0.12f, depth), 0.02f);
        AddPart(s, "Factory_Floor", floor, FloorEpoxy);

        if (!aisleLines) return;
        var lines = new MeshBuilder();
        float half = depth * 0.5f;
        float zLine = Math.Min(lineZ, half - 0.45f);
        float halfLen = width * 0.43f;
        foreach (float sign in new[] { -1f, 1f })
        {
            lines.AddBox(V(0, 0.002f, sign * zLine), V(width * 0.86f, 0.004f, 0.075f));
            lines.AddBox(V(sign * halfLen, 0.002f, 0), V(0.075f, 0.004f, zLine * 2f));
        }
        AddPart(s, "Floor_AisleLines", lines, FloorLine);
    }

    /// <summary>Factory back wall with wainscot, structural columns and high windows. Front face is at <paramref name="frontZ"/>.</summary>
    private static void BuildBackWall(SceneService s, float frontZ, float width, float height, bool windows = true, float columnSpacing = 3.2f)
    {
        var wall = new MeshBuilder();
        wall.AddBox(V(0, height * 0.5f, frontZ + 0.12f), V(width, height, 0.24f), 0.02f);
        var wallVm = AddPart(s, "Factory_Wall", wall, WallGrey);

        var wainscot = new MeshBuilder();
        wainscot.AddBox(V(0, 0.60f, frontZ - 0.015f), V(width - 0.12f, 1.08f, 0.03f));
        AddChild(s, wallVm, "Wall_Wainscot", wainscot, WallBlue);

        var stripe = new MeshBuilder();
        stripe.AddBox(V(0, 1.16f, frontZ - 0.022f), V(width - 0.12f, 0.065f, 0.038f));
        AddChild(s, wallVm, "Wall_SafetyStripe", stripe, SafetyYellow);

        int columnCount = Math.Max(2, (int)MathF.Round(width / columnSpacing) + 1);
        float firstX = -width * 0.5f + 0.55f;
        float lastX = width * 0.5f - 0.55f;
        var columns = new MeshBuilder();
        var glass = new MeshBuilder();
        var frames = new MeshBuilder();
        for (int i = 0; i < columnCount; i++)
        {
            float x = columnCount == 1 ? 0f : firstX + (lastX - firstX) * i / (columnCount - 1);
            columns.AddBox(V(x, height * 0.5f, frontZ - 0.115f), V(0.26f, height, 0.035f), 0.006f);
            columns.AddBox(V(x, height * 0.5f, frontZ - 0.02f), V(0.26f, height, 0.03f), 0.004f);
            columns.AddBox(V(x, height * 0.5f, frontZ - 0.07f), V(0.07f, height, 0.10f), 0.004f);
            columns.AddBox(V(x, 0.035f, frontZ - 0.10f), V(0.38f, 0.07f, 0.32f), 0.008f);
            foreach (float dz in new[] { -0.145f, -0.055f })
                foreach (float dx in new[] { -0.14f, 0.14f })
                    columns.AddPrismY(V(x + dx, 0.085f, frontZ + dz), 6, 0.024f, 0.03f, 15f);
        }
        AddChild(s, wallVm, "Wall_Columns", columns, SteelDark);

        if (windows)
        {
            float winY = height * 0.70f;
            for (int i = 0; i < columnCount - 1; i++)
            {
                float x0 = columnCount == 1 ? 0f : firstX + (lastX - firstX) * i / (columnCount - 1);
                float x1 = columnCount == 1 ? 0f : firstX + (lastX - firstX) * (i + 1) / (columnCount - 1);
                float cx = (x0 + x1) * 0.5f;
                float ww = MathF.Min(1.55f, x1 - x0 - 0.75f);
                if (ww < 0.5f) continue;
                float wh = 0.9f;
                glass.AddBox(V(cx, winY, frontZ - 0.028f), V(ww, wh, 0.032f));
                float ft = 0.065f, fd = 0.075f, fz = frontZ - 0.045f;
                frames.AddBox(V(cx, winY + wh * 0.5f, fz), V(ww + ft * 2f, ft, fd), 0.006f);
                frames.AddBox(V(cx, winY - wh * 0.5f, fz), V(ww + ft * 2f, ft, fd), 0.006f);
                frames.AddBox(V(cx - ww * 0.5f - ft * 0.5f, winY, fz), V(ft, wh, fd), 0.006f);
                frames.AddBox(V(cx + ww * 0.5f + ft * 0.5f, winY, fz), V(ft, wh, fd), 0.006f);
                frames.AddBox(V(cx, winY, fz), V(0.045f, wh, fd), 0.004f);
            }
        }
        if (glass.VertexCount > 0) AddChild(s, wallVm, "Wall_Windows", glass, GlassDark);
        if (frames.VertexCount > 0) AddChild(s, wallVm, "Wall_WindowFrames", frames, SteelMid);
    }

    /// <summary>Industrial articulated robot arm. Local +X is the reach direction.</summary>
    private static void BuildRobot(SceneService s, float x, float z, float yawDeg, float yBase = 0f, float scale = 1f)
    {
        // Joint centres (local, X = forward, Y = up)
        var S = V(0.02f, 0.64f, 0f);
        var E = V(0.40f, 1.30f, 0f);
        var W = V(1.00f, 0.98f, 0f);
        var T = V(1.12f, 0.92f, 0f);

        SceneObjectViewModel Finish(SceneObjectViewModel vm)
        {
            if (scale != 1f)
            {
                vm.ScaleX = scale;
                vm.ScaleY = scale;
                vm.ScaleZ = scale;
            }
            return vm;
        }

        var baseMb = new MeshBuilder();
        baseMb.AddBox(V(0, 0.03f, 0), V(0.66f, 0.06f, 0.66f), 0.012f);
        foreach (float bx in new[] { -0.24f, 0.24f })
            foreach (float bz in new[] { -0.24f, 0.24f })
                baseMb.AddPrismY(V(bx, 0.085f, bz), 6, 0.028f, 0.05f, 15f);
        baseMb.AddCylinder(V(0, 0.18f, 0), 0.20f, 0.24f, 24, 0.02f);
        baseMb.AddCylinder(V(0, 0.325f, 0), 0.25f, 0.05f, 24, 0.012f);
        Finish(AddPart(s, "Robot_Base", baseMb, SteelDark, x, yBase, z, rotY: yawDeg));

        var armMb = new MeshBuilder();
        armMb.AddCylinder(V(0, 0.44f, 0), 0.215f, 0.19f, 24, 0.025f);
        armMb.AddBar(S, E, 0.20f, 0.22f, 0.035f);
        armMb.AddBar(E, W, 0.15f, 0.17f, 0.030f);
        armMb.AddBar(W, T, 0.09f, 0.11f, 0.020f);
        armMb.AddBox(V(-0.10f, 0.58f, 0), V(0.18f, 0.17f, 0.20f), 0.03f);
        Finish(AddPart(s, "Robot_Arm", armMb, SafetyOrange, x, yBase, z, rotY: yawDeg));

        var jointsMb = new MeshBuilder();
        AddCylZ(jointsMb, S.X, S.Y, 0f, 0.165f, 0.30f, 24, 0.022f);
        AddCylZ(jointsMb, E.X, E.Y, 0f, 0.125f, 0.24f, 24, 0.018f);
        AddCylZ(jointsMb, W.X, W.Y, 0f, 0.090f, 0.19f, 20, 0.014f);
        AddCylX(jointsMb, S.X, S.Y, 0.135f, 0.09f, 0.02f, 16);
        AddCylX(jointsMb, S.X, S.Y, -0.135f, 0.09f, 0.02f, 16);
        AddCylX(jointsMb, E.X, E.Y, 0.11f, 0.07f, 0.02f, 16);
        AddCylX(jointsMb, E.X, E.Y, -0.11f, 0.07f, 0.02f, 16);
        Finish(AddPart(s, "Robot_Joints", jointsMb, SteelDark, x, yBase, z, rotY: yawDeg));

        var toolMb = new MeshBuilder();
        toolMb.AddCylinder(V(T.X, T.Y + 0.02f, 0), 0.055f, 0.07f, 20, 0.01f);
        toolMb.AddBox(V(T.X, T.Y - 0.09f, 0), V(0.16f, 0.13f, 0.22f), 0.022f);
        toolMb.AddBox(V(T.X - 0.02f, T.Y - 0.205f, 0.075f), V(0.045f, 0.15f, 0.045f), 0.008f);
        toolMb.AddBox(V(T.X - 0.02f, T.Y - 0.205f, -0.075f), V(0.045f, 0.15f, 0.045f), 0.008f);
        toolMb.AddBox(V(T.X - 0.02f, T.Y - 0.275f, 0.075f), V(0.07f, 0.035f, 0.06f), 0.008f);
        toolMb.AddBox(V(T.X - 0.02f, T.Y - 0.275f, -0.075f), V(0.07f, 0.035f, 0.06f), 0.008f);
        var toolVm = Finish(AddPart(s, "Robot_Tool", toolMb, Aluminum, x, yBase, z, rotY: yawDeg));

        var padsMb = new MeshBuilder();
        padsMb.AddBox(V(T.X - 0.02f, T.Y - 0.268f, 0.045f), V(0.06f, 0.06f, 0.012f));
        padsMb.AddBox(V(T.X - 0.02f, T.Y - 0.268f, -0.045f), V(0.06f, 0.06f, 0.012f));
        AddChild(s, toolVm, "Robot_ToolPads", padsMb, Rubber);

        var cableMb = new MeshBuilder();
        cableMb.AddTubePath(new[]
        {
            V(-0.20f, 0.30f, -0.12f), V(-0.17f, 0.52f, -0.145f), V(0.04f, 0.67f, -0.15f),
            V(0.26f, 1.04f, -0.145f), V(0.38f, 1.20f, -0.14f), V(0.58f, 1.18f, -0.135f),
            V(0.86f, 1.04f, -0.13f), V(1.00f, 0.97f, -0.12f), V(1.07f, 0.94f, -0.075f)
        }, 0.022f, 8);
        Finish(AddPart(s, "Robot_Cable", cableMb, Rubber, x, yBase, z, rotY: yawDeg));
    }

    /// <summary>Floor-standing electrical control cabinet with HMI, push buttons and lamps. Front faces local -Z.</summary>
    private static void BuildControlCabinet(SceneService s, float x, float z, float yawDeg)
    {
        var body = new MeshBuilder();
        body.AddBox(V(0, 0.92f, 0), V(0.82f, 1.62f, 0.42f), 0.02f);
        body.AddBox(V(0, 0.93f, -0.215f), V(0.74f, 1.48f, 0.022f), 0.008f);
        var cab = AddPart(s, "Control_Cabinet", body, PanelGrey, x, 0, z, rotY: yawDeg);

        var trim = new MeshBuilder();
        trim.AddBox(V(0, 0.06f, 0), V(0.86f, 0.12f, 0.46f), 0.012f);
        trim.AddBox(V(0, 1.76f, 0), V(0.86f, 0.05f, 0.46f), 0.010f);
        trim.AddBox(V(0.362f, 0.55f, -0.232f), V(0.026f, 0.12f, 0.03f), 0.004f);
        trim.AddBox(V(0.362f, 1.30f, -0.232f), V(0.026f, 0.12f, 0.03f), 0.004f);
        trim.AddBox(V(-0.33f, 1.00f, -0.238f), V(0.03f, 0.18f, 0.035f), 0.006f);
        for (int i = 0; i < 5; i++)
            trim.AddBox(V(0, 0.30f + i * 0.022f, -0.228f), V(0.44f, 0.011f, 0.006f));
        trim.AddBox(V(0.14f, 1.48f, -0.232f), V(0.34f, 0.25f, 0.02f), 0.006f);
        AddChild(s, cab, "Cabinet_Trim", trim, SteelDark);

        var screen = new MeshBuilder();
        screen.AddBox(V(0.14f, 1.48f, -0.244f), V(0.28f, 0.19f, 0.012f), 0.003f);
        AddChild(s, cab, "Cabinet_Screen", screen, BlackScreen);

        var yellow = new MeshBuilder();
        AddCylZ(yellow, -0.20f, 1.22f, -0.23f, 0.056f, 0.014f, 20);
        AddCylZ(yellow, 0.10f, 1.05f, -0.228f, 0.036f, 0.008f, 16);
        AddChild(s, cab, "Cabinet_EStopBase", yellow, SafetyYellow);

        var red = new MeshBuilder();
        AddCylZ(red, -0.20f, 1.22f, -0.25f, 0.03f, 0.03f, 18, 0.008f);
        AddCylZ(red, 0.10f, 1.05f, -0.238f, 0.024f, 0.02f, 16, 0.006f);
        AddCylZ(red, 0.02f, 1.13f, -0.234f, 0.018f, 0.016f, 14, 0.004f);
        AddChild(s, cab, "Cabinet_ButtonsRed", red, Red);

        var greenLeds = new MeshBuilder();
        AddCylZ(greenLeds, -0.02f, 1.05f, -0.234f, 0.018f, 0.016f, 14, 0.004f);
        AddCylZ(greenLeds, -0.09f, 1.05f, -0.234f, 0.018f, 0.016f, 14, 0.004f);
        AddChild(s, cab, "Cabinet_LampsGreen", greenLeds, BeaconGreen);

        var amber = new MeshBuilder();
        AddCylZ(amber, 0.02f, 1.13f, -0.242f, 0.016f, 0.016f, 14, 0.004f);
        AddChild(s, cab, "Cabinet_LampsAmber", amber, BeaconAmber);
    }

    /// <summary>Three-tier signal tower on a pole. Root sits at floor/base level.</summary>
    private static void BuildStackLight(SceneService s, float x, float baseY, float z)
    {
        var pole = new MeshBuilder();
        pole.AddCylinder(V(0, 0.015f, 0), 0.06f, 0.03f, 20, 0.006f);
        pole.AddCylinder(V(0, 0.175f, 0), 0.02f, 0.29f, 14);
        pole.AddCylinder(V(0, 0.3175f, 0), 0.052f, 0.035f, 20, 0.006f);
        pole.AddCylinder(V(0, 0.56f, 0), 0.052f, 0.03f, 20, 0.006f);
        var root = AddPart(s, "Stack_Light", pole, SteelLight, x, baseY, z);

        var green = new MeshBuilder();
        green.AddCylinder(V(0, 0.37f, 0), 0.048f, 0.07f, 20, 0.008f);
        AddChild(s, root, "Stack_LensGreen", green, BeaconGreen);

        var amber = new MeshBuilder();
        amber.AddCylinder(V(0, 0.44f, 0), 0.048f, 0.07f, 20, 0.008f);
        AddChild(s, root, "Stack_LensAmber", amber, BeaconAmber);

        var red = new MeshBuilder();
        red.AddCylinder(V(0, 0.51f, 0), 0.048f, 0.07f, 20, 0.008f);
        AddChild(s, root, "Stack_LensRed", red, BeaconRed);
    }

    /// <summary>Safety fence panel run from <paramref name="a"/> to <paramref name="b"/> on the floor.</summary>
    private static void BuildFenceRun(SceneService s, string name, Vector3D<float> a, Vector3D<float> b, float height = 1.6f)
    {
        float dx = b.X - a.X, dz = b.Z - a.Z;
        float length = MathF.Sqrt(dx * dx + dz * dz);
        if (length < 0.2f) return;

        var frame = new MeshBuilder();
        int spans = Math.Max(1, (int)MathF.Round(length / 1.15f));
        for (int i = 0; i <= spans; i++)
        {
            float t = i / (float)spans;
            var p = a + new Vector3D<float>(dx * t, 0f, dz * t);
            frame.AddBox(V(p.X, height * 0.5f, p.Z), V(0.06f, height, 0.06f), 0.01f);
            frame.AddBox(V(p.X, 0.015f, p.Z), V(0.18f, 0.03f, 0.18f), 0.006f);
        }
        frame.AddBar(a + V(0, height - 0.04f, 0), b + V(0, height - 0.04f, 0), 0.05f, 0.045f, 0.008f);
        frame.AddBar(a + V(0, 0.18f, 0), b + V(0, 0.18f, 0), 0.05f, 0.045f, 0.008f);
        var root = AddPart(s, name, frame, SafetyYellow);

        var mesh = new MeshBuilder();
        float bottom = 0.21f, top = height - 0.075f;
        int verticals = Math.Max(2, (int)MathF.Round(length / 0.16f));
        for (int i = 1; i < verticals; i++)
        {
            float t = i / (float)verticals;
            float px = a.X + dx * t, pz = a.Z + dz * t;
            mesh.AddBox(V(px, (bottom + top) * 0.5f, pz), V(0.012f, top - bottom, 0.012f));
        }
        int horizontals = 5;
        for (int i = 1; i < horizontals; i++)
        {
            float y = bottom + (top - bottom) * i / horizontals;
            mesh.AddBar(a + V(0, y, 0), b + V(0, y, 0), 0.012f, 0.012f);
        }
        AddChild(s, root, name + "_Mesh", mesh, SteelDark);
    }

    /// <summary>Open-top industrial tote bin with sloped ribbed walls and a reinforced rim.</summary>
    private static void BuildToteBin(SceneService s, string name, float x, float z, float yawDeg, Mat mat,
        float w = 0.95f, float d = 0.74f, float h = 0.46f)
    {
        float wallH = h - 0.04f;
        float lip = MathF.Min(0.075f, wallH * 0.2f);
        float tilt = MathF.Atan(lip / wallH) * 180f / MathF.PI;
        float halfW = w * 0.5f - 0.02f, halfD = d * 0.5f - 0.02f;

        var body = new MeshBuilder();
        body.AddBox(V(0, 0.025f, 0), V(w - 0.10f, 0.05f, d - 0.10f), 0.01f);
        body.AddBox(V(0, 0.03f + wallH * 0.5f, -(halfD - lip * 0.5f)), V(w - 0.04f, wallH, 0.035f), 0f, MeshBuilder.Rigid(0, 0, 0, pitchDeg: -tilt));
        body.AddBox(V(0, 0.03f + wallH * 0.5f, +(halfD - lip * 0.5f)), V(w - 0.04f, wallH, 0.035f), 0f, MeshBuilder.Rigid(0, 0, 0, pitchDeg: tilt));
        body.AddBox(V(-(halfW - lip * 0.5f), 0.03f + wallH * 0.5f, 0), V(0.035f, wallH, d - 0.06f), 0f, MeshBuilder.Rigid(0, 0, 0, rollDeg: tilt));
        body.AddBox(V(+(halfW - lip * 0.5f), 0.03f + wallH * 0.5f, 0), V(0.035f, wallH, d - 0.06f), 0f, MeshBuilder.Rigid(0, 0, 0, rollDeg: -tilt));

        // vertical ribs on front/back and sides (attached to the tilted wall planes)
        float wallCy = 0.03f + wallH * 0.5f;
        for (int side = -1; side <= 1; side += 2)
        {
            var fbFrame = MeshBuilder.Rigid(0f, wallCy, side * (halfD - lip * 0.5f), pitchDeg: side * tilt);
            for (int i = -2; i <= 2; i++)
            {
                float cx = i * w * 0.17f;
                body.AddBox(V(cx, 0f, side * 0.028f), V(0.03f, wallH * 0.86f, 0.022f), 0.005f, fbFrame);
            }
            var lrFrame = MeshBuilder.Rigid(side * (halfW - lip * 0.5f), wallCy, 0f, rollDeg: -side * tilt);
            for (int i = -1; i <= 1; i++)
            {
                float cz = i * d * 0.26f;
                body.AddBox(V(side * 0.028f, 0f, cz), V(0.022f, wallH * 0.86f, 0.03f), 0.005f, lrFrame);
            }
        }
        var root = AddPart(s, name, body, mat, x, 0, z, rotY: yawDeg);

        var rim = new MeshBuilder();
        float rimY = h - 0.022f;
        rim.AddBox(V(0, rimY, -(halfD + 0.012f)), V(w, 0.045f, 0.045f), 0.010f);
        rim.AddBox(V(0, rimY, +(halfD + 0.012f)), V(w, 0.045f, 0.045f), 0.010f);
        rim.AddBox(V(-(halfW + 0.012f), rimY, 0), V(0.045f, 0.045f, d), 0.010f);
        rim.AddBox(V(+(halfW + 0.012f), rimY, 0), V(0.045f, 0.045f, d), 0.010f);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                rim.AddBox(V(sx * (halfW + 0.012f), rimY + 0.004f, sz * (halfD + 0.012f)), V(0.07f, 0.058f, 0.07f), 0.012f);
        AddChild(s, root, name + "_Rim", rim, SteelLight);
    }

    private static void BuildPallet(SceneService s, string name, float x, float z, float yawDeg = 0f, float y = 0f)
    {
        var mb = new MeshBuilder();
        // bottom boards (along X)
        foreach (float bz in new[] { -0.42f, 0f, 0.42f })
            mb.AddBox(V(0, 0.011f, bz), V(1.20f, 0.022f, 0.10f), 0.003f);
        // blocks
        foreach (float bx in new[] { -0.52f, 0f, 0.52f })
            foreach (float bz in new[] { -0.42f, 0f, 0.42f })
                mb.AddBox(V(bx, 0.072f, bz), V(0.12f, 0.10f, 0.12f), 0.004f);
        // deck boards (along X)
        foreach (float bz in new[] { -0.43f, -0.215f, 0f, 0.215f, 0.43f })
            mb.AddBox(V(0, 0.133f, bz), V(1.20f, 0.022f, 0.135f), 0.003f);
        AddPart(s, name, mb, Wood, x, y, z, rotY: yawDeg);
    }

    private static SceneObjectViewModel BuildCarton(SceneService s, string name, float x, float bottomY, float z,
        float w, float h, float d, Mat mat, float yawDeg = 0f, float tiltZDeg = 0f, float tiltXDeg = 0f, bool withLabel = true)
    {
        var mb = new MeshBuilder();
        mb.AddBox(V(0, h * 0.5f, 0), V(w, h, d), 0.015f);
        var carton = AddPart(s, name, mb, mat, x, bottomY, z, rotX: tiltXDeg, rotY: yawDeg, rotZ: tiltZDeg);

        var tape = new MeshBuilder();
        tape.AddBox(V(0, h + 0.002f, 0), V(0.06f, 0.004f, d + 0.004f));
        tape.AddBox(V(0, h - 0.055f, -(d * 0.5f + 0.002f)), V(0.06f, 0.11f, 0.004f));
        tape.AddBox(V(0, h - 0.055f, +(d * 0.5f + 0.002f)), V(0.06f, 0.11f, 0.004f));
        AddChild(s, carton, name + "_Tape", tape, Tape);

        if (withLabel)
        {
            var label = new MeshBuilder();
            label.AddBox(V(-w * 0.22f, h * 0.46f, -(d * 0.5f + 0.0025f)), V(0.14f, 0.095f, 0.004f));
            label.AddBox(V(w * 0.24f, h * 0.88f, -(d * 0.5f + 0.0025f)), V(0.09f, 0.045f, 0.004f));
            AddChild(s, carton, name + "_Label", label, LabelWhite);
        }
        return carton;
    }

    // ---------- shared workpiece builders ----------

    /// <summary>Red control box workpiece with door seam, latch and corner bolts (single mesh, red).</summary>
    private static void BuildRedBoxWorkpiece(SceneService s, string name, float x, float beltTop, float z, Random rng)
    {
        var mb = new MeshBuilder();
        float w = 0.56f, h = 0.50f, d = 0.56f;
        mb.AddBox(V(0, h * 0.5f, 0), V(w, h, d), 0.022f);
        // raised door panel on the front (-Z)
        mb.AddBox(V(0, h * 0.5f + 0.005f, -(d * 0.5f + 0.008f)), V(w - 0.10f, h - 0.10f, 0.02f), 0.012f);
        // latch / handle block
        mb.AddBox(V(-w * 0.32f, h * 0.52f, -(d * 0.5f + 0.024f)), V(0.045f, 0.11f, 0.025f), 0.008f);
        // corner bolts on front
        foreach (float bx in new[] { -w * 0.40f, w * 0.40f })
            foreach (float by in new[] { 0.065f, h - 0.065f })
                AddCylZ(mb, bx, by, -(d * 0.5f + 0.002f), 0.018f, 0.018f, 10, 0.003f);
        // mounting feet
        foreach (float bx in new[] { -w * 0.34f, w * 0.34f })
            mb.AddBox(V(bx, 0.012f, 0), V(0.07f, 0.024f, d * 0.86f), 0.005f);
        AddPart(s, name, mb, Red, x, beltTop, z, rotY: (float)(rng.NextDouble() - 0.5) * 6f);
    }

    /// <summary>Green cast valve body: flanged ball with two flanged pipe ports and a top bonnet.</summary>
    private static void BuildGreenValveWorkpiece(SceneService s, string name, float x, float beltTop, float z, Random rng)
    {
        var mb = new MeshBuilder();
        float r = 0.205f;
        mb.AddSphere(V(0, 0.30f, 0), r, 22, 14);
        foreach (float sx in new[] { -1f, 1f })
        {
            var xf = MeshBuilder.Rigid(sx * 0.22f, 0.30f, 0f, rollDeg: -90f);
            mb.AddCylinder(Vector3D<float>.Zero, 0.085f, 0.24f, 20, 0.012f, xf);
            mb.AddCylinder(Vector3D<float>.Zero, 0.125f, 0.04f, 20, 0.01f, MeshBuilder.Rigid(sx * 0.33f, 0.30f, 0f, rollDeg: -90f));
        }
        // bonnet on top
        mb.AddCylinder(V(0, 0.56f, 0), 0.085f, 0.10f, 20, 0.012f);
        mb.AddCylinder(V(0, 0.625f, 0), 0.11f, 0.03f, 20, 0.008f);
        mb.AddCylinder(V(0, 0.02f, 0), 0.19f, 0.04f, 20, 0.008f); // base ring
        AddPart(s, name, mb, Green, x, beltTop, z, rotY: (float)(rng.NextDouble() - 0.5) * 30f);
    }

    /// <summary>Blue steel drum with rolled hoops, chimes and lid/bung details.</summary>
    private static void BuildBlueDrumWorkpiece(SceneService s, string name, float x, float beltTop, float z, Random rng)
    {
        var mb = new MeshBuilder();
        float r = 0.25f, h = 0.64f;
        // body with chimes
        var profile = new List<(float, float)>
        {
            (0f, 0f), (r - 0.015f, 0f), (r, 0.015f), (r, 0.055f), (r - 0.006f, 0.06f),
            (r - 0.006f, 0.075f), (r - 0.022f, 0.085f), (r - 0.022f, 0.205f), (r - 0.006f, 0.215f),
            (r - 0.006f, 0.229f), (r - 0.022f, 0.239f), (r - 0.022f, 0.401f), (r - 0.006f, 0.411f),
            (r - 0.006f, 0.425f), (r - 0.022f, 0.435f), (r - 0.022f, 0.555f), (r - 0.006f, 0.565f),
            (r - 0.006f, 0.58f), (r, 0.585f), (r, 0.625f), (r - 0.015f, h), (r - 0.035f, h),
            (r - 0.045f, h - 0.015f), (0f, h - 0.015f)
        };
        mb.AddLathe(profile, 28);
        // lid bungs
        mb.AddCylinder(V(0.13f, h - 0.010f, 0.05f), 0.042f, 0.026f, 16, 0.006f);
        mb.AddCylinder(V(-0.14f, h - 0.010f, -0.06f), 0.024f, 0.022f, 14, 0.005f);
        AddPart(s, name, mb, Blue, x, beltTop, z, rotY: (float)(rng.NextDouble() - 0.5) * 60f);
    }

    private static SceneObjectViewModel BuildCartonWorkpiece(SceneService s, string name, float x, float beltTop, float z, Random rng)
    {
        float w = 0.52f, h = 0.44f, d = 0.50f;
        return BuildCarton(s, name, x, beltTop, z, w, h, d, CartonBrown, yawDeg: (float)(rng.NextDouble() - 0.5) * 14f,
            tiltXDeg: 0f, tiltZDeg: 0f, withLabel: true);
    }

    private static void BuildDefectBoxWorkpiece(SceneService s, string name, string markerName, float x, float beltTop, float z, Random rng)
    {
        var mb = new MeshBuilder();
        float w = 0.56f, h = 0.50f, d = 0.56f;
        mb.AddBox(V(0, h * 0.5f, 0), V(w, h, d), 0.022f);
        // rough cut corner (missing corner => visual defect)
        mb.AddBox(V(-w * 0.34f, h - 0.02f, -d * 0.34f), V(0.16f, 0.06f, 0.16f), 0.01f);
        var yaw = (float)(rng.NextDouble() - 0.5) * 8f;
        AddPart(s, name, mb, RedDark, x, beltTop, z, rotY: yaw);

        var marker = new MeshBuilder();
        marker.AddBox(V(0, 0.17f, 0), V(0.055f, 0.34f, 0.055f), 0.008f);
        marker.AddBox(V(0, 0.355f, 0), V(0.12f, 0.09f, 0.02f), 0.006f);
        marker.AddCylinder(V(0, 0.012f, 0), 0.075f, 0.024f, 16, 0.005f);
        AddPart(s, markerName, marker, Rubber, x, beltTop + h, z, rotY: yaw + 15f);
    }
}
