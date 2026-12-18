using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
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
}

public sealed record SceneCameraPreset(Vector3D<float> Target, float Distance, float PitchDegrees, float YawDegrees, float FovDegrees);

/// <summary>Procedural industrial 3D scenes for virtual-camera / machine-vision testing.</summary>
public static class IndustrialSceneGenerator
{
    public static SceneCameraPreset GetCameraPreset(IndustrialSceneType type) => type switch
    {
        IndustrialSceneType.InspectionLine => new(new Vector3D<float>(0f, 0.65f, 0f), 6.4f, -14f, 90f, 48f),
        IndustrialSceneType.BinPicking => new(new Vector3D<float>(0f, 0.25f, 0f), 2.2f, -38f, 90f, 45f),
        IndustrialSceneType.Palletizing => new(new Vector3D<float>(0f, 0.62f, 0f), 4.2f, -22f, 90f, 45f),
        IndustrialSceneType.Assembly => new(new Vector3D<float>(0f, 0.16f, 0f), 1.55f, -33f, 90f, 45f),
        IndustrialSceneType.Measurement => new(new Vector3D<float>(0f, 0.12f, 0f), 1.8f, -28f, 90f, 45f),
        IndustrialSceneType.SurfaceDefect => new(new Vector3D<float>(0f, 0.04f, 0f), 1.35f, -42f, 90f, 45f),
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
    }

    // ---------- scene builders ----------

    private static void BuildInspectionLine(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        AddFloor(s, 14f, 10f, 0.22f, 0.23f, 0.26f);
        var wall = AddBox(s, "Factory_Wall", 0f, 2.4f, 1.5f, 16f, 5.2f, 0.2f, 0.30f, 0.31f, 0.34f, 0f, 0.9f);
        AddBox(s, "Wall_Decoy_Red", -1.8f, 2.2f, 1.36f, 0.8f, 0.8f, 0.06f, 0.80f, 0.26f, 0.19f);
        AddBox(s, "Wall_Decoy_Blue", 1.8f, 2.2f, 1.36f, 0.8f, 0.8f, 0.06f, 0.20f, 0.44f, 0.86f);

        const float beltTop = 0.5f;
        AddBox(s, "Conveyor_Belt", 0f, beltTop - 0.12f, 0f, 6.8f, 0.24f, 1.6f, 0.40f, 0.41f, 0.45f, 0.05f, 0.7f);
        for (int i = 0; i < 2; i++)
            AddBox(s, $"Conveyor_Rail_{i}", 0f, beltTop + 0.06f, (i == 0 ? 1f : -1f) * 0.83f, 6.8f, 0.12f, 0.06f, 0.42f, 0.44f, 0.48f, 0.35f, 0.45f);
        for (int i = -2; i <= 2; i++)
            AddBox(s, $"Belt_Leg_{i}", i * 1.5f, (beltTop - 0.24f) / 2f, 0f, 0.16f, beltTop - 0.24f, 0.16f, 0.30f, 0.31f, 0.34f, 0.3f, 0.55f);

        for (int i = 0; i < 2; i++)
            AddBox(s, $"Station_Post_{i}", (i == 0 ? -1f : 1f) * 1.0f, beltTop + 0.75f, -1.15f, 0.12f, 1.5f, 0.12f, 0.55f, 0.57f, 0.60f, 0.4f, 0.4f);
        AddBox(s, "Station_Beam", 0f, beltTop + 1.52f, -1.15f, 2.3f, 0.10f, 0.10f, 0.55f, 0.57f, 0.60f, 0.4f, 0.4f);
        AddBox(s, "Station_Line_0", -0.75f, 0.012f, 0f, 0.03f, 0.02f, 1.6f, 0.92f, 0.78f, 0.16f, 0.1f, 0.7f);
        AddBox(s, "Station_Line_1", 0.75f, 0.012f, 0f, 0.03f, 0.02f, 1.6f, 0.92f, 0.78f, 0.16f, 0.1f, 0.7f);
        AddSphere(s, "Station_Beacon_Red", 0f, beltTop + 1.76f, -1.15f, 0.18f, 0.18f, 0.18f, 0.94f, 0.24f, 0.20f, 0.05f, 0.35f);

        AddBox(s, "Bin_OK", 4.9f, 0.45f, 0f, 0.9f, 0.9f, 1.0f, 0.20f, 0.42f, 0.28f, 0.1f, 0.6f);
        AddBox(s, "Bin_NG", -4.9f, 0.45f, 0f, 0.9f, 0.9f, 1.0f, 0.55f, 0.16f, 0.12f, 0.1f, 0.6f);

        int count = Math.Clamp(options.WorkpieceCount, 3, 12);
        float[] xs = { -2.4f, -0.9f, 0.6f, 2.1f, -1.65f, -0.15f, 1.35f, 2.7f, -2.9f, 0.0f, 1.8f, 3.0f };
        for (int i = 0; i < count; i++)
        {
            float x = xs[i % xs.Length] + (float)(rng.NextDouble() - 0.5) * 0.15f;
            int kind = i % 4;
            if (kind == 0)
            {
                AddBox(s, $"WP_Red_Box_{i:00}", x, beltTop + 0.45f, 0f, 0.9f, 0.9f, 0.9f, 0.82f, 0.28f, 0.20f, 0.08f, 0.55f);
            }
            else if (kind == 1)
            {
                AddSphere(s, $"WP_Green_Sphere_{i:00}", x, beltTop + 0.45f, 0f, 0.9f, 0.9f, 0.9f, 0.20f, 0.68f, 0.30f, 0.08f, 0.55f);
            }
            else if (kind == 2)
            {
                AddCylinder(s, $"WP_Blue_Drum_{i:00}", x, beltTop + 0.30f, 0f, 0.9f, 0.60f, 0.9f, 0.22f, 0.46f, 0.88f, 0.08f, 0.55f);
            }
            else if (options.IncludeDefects && i == 3)
            {
                AddBox(s, $"WP_Defect_Box_{i:00}", x, beltTop + 0.45f, 0f, 0.9f, 0.9f, 0.9f, 0.26f, 0.08f, 0.06f, 0.08f, 0.6f);
                AddBox(s, $"WP_Defect_Marker_{i:00}", x, beltTop + 1.05f, 0f, 0.14f, 0.30f, 0.14f, 0.05f, 0.05f, 0.05f, 0f, 0.85f);
            }
            else
            {
                AddBox(s, $"WP_Carton_{i:00}", x, beltTop + 0.30f, 0f, 0.7f, 0.6f, 0.7f, 0.72f, 0.55f, 0.32f, 0.05f, 0.7f);
            }
        }
    }

    private static void BuildBinPicking(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        AddFloor(s, 8f, 6f, 0.16f, 0.17f, 0.19f);
        AddBox(s, "Bin_Base", 0f, 0.03f, 0f, 1.8f, 0.06f, 1.2f, 0.28f, 0.30f, 0.34f, 0.2f, 0.6f);
        AddBox(s, "Bin_Wall_Left", -0.9f, 0.22f, 0f, 0.06f, 0.38f, 1.2f, 0.35f, 0.37f, 0.42f, 0.3f, 0.5f);
        AddBox(s, "Bin_Wall_Right", 0.9f, 0.22f, 0f, 0.06f, 0.38f, 1.2f, 0.35f, 0.37f, 0.42f, 0.3f, 0.5f);
        AddBox(s, "Bin_Wall_Back", 0f, 0.22f, 0.6f, 1.8f, 0.38f, 0.06f, 0.35f, 0.37f, 0.42f, 0.3f, 0.5f);
        AddBox(s, "Bin_Wall_Front", 0f, 0.085f, -0.6f, 1.8f, 0.11f, 0.04f, 0.35f, 0.37f, 0.42f, 0.3f, 0.5f);

        int count = Math.Clamp(options.WorkpieceCount, 4, 18);
        for (int i = 0; i < count; i++)
        {
            float angle = 2f * MathF.PI * i * 0.618f + (float)rng.NextDouble() * 0.5f;
            float radius = 0.12f + 0.42f * MathF.Sqrt((i + 1f) / count);
            float x = Math.Clamp(MathF.Cos(angle) * radius * 1.05f, -0.68f, 0.68f);
            float z = Math.Clamp(MathF.Sin(angle) * radius * 0.62f, -0.40f, 0.40f);
            float y = 0.11f + (float)rng.NextDouble() * 0.14f + (i % 3) * 0.025f;
            int kind = i % 3;
            if (kind == 0)
            {
                var part = AddCylinder(s, $"Part_{i:00}_SteelShaft", x, y, z, 0.11f, 0.24f, 0.11f, 0.62f, 0.64f, 0.68f, 0.85f, 0.28f);
                part.RotationX = 90f + (float)(rng.NextDouble() - 0.5) * 20f;
                part.RotationZ = (float)(rng.NextDouble() - 0.5) * 25f;
                part.RotationY = (float)rng.NextDouble() * 360f;
            }
            else if (kind == 1)
            {
                var part = AddBox(s, $"Part_{i:00}_BrassBlock", x, y, z, 0.22f, 0.10f, 0.16f, 0.78f, 0.55f, 0.22f, 0.7f, 0.35f);
                part.RotationY = (float)rng.NextDouble() * 360f;
                part.RotationX = (float)(rng.NextDouble() - 0.5) * 30f;
                part.RotationZ = (float)(rng.NextDouble() - 0.5) * 30f;
            }
            else
            {
                var part = AddSphere(s, $"Part_{i:00}_BlueBall", x, y + 0.03f, z, 0.18f, 0.18f, 0.18f, 0.20f, 0.45f, 0.85f, 0.25f, 0.4f);
                part.RotationY = (float)rng.NextDouble() * 360f;
            }
        }
        if (options.IncludeDefects)
        {
            var miss = AddBox(s, "Part_Defect_MissingHole", 0.35f, 0.25f, -0.20f, 0.22f, 0.12f, 0.16f, 0.80f, 0.16f, 0.14f, 0.4f, 0.5f);
            miss.RotationY = 40f;
        }
    }

    private static void BuildPalletizing(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        AddFloor(s, 8f, 6f, 0.16f, 0.17f, 0.19f);
        for (int i = 0; i < 3; i++)
            AddBox(s, $"Pallet_BottomSlat_{i}", 0f, 0.045f, (i - 1) * 0.38f, 1.35f, 0.07f, 0.14f, 0.62f, 0.46f, 0.28f, 0f, 0.85f);
        for (int i = 0; i < 5; i++)
            AddBox(s, $"Pallet_Deck_{i}", (i - 2) * 0.30f, 0.115f, 0f, 0.20f, 0.035f, 1.15f, 0.70f, 0.54f, 0.34f, 0f, 0.8f);
        AddBox(s, "Pallet_Block_L", -0.6f, 0.08f, 0f, 0.12f, 0.08f, 1.1f, 0.58f, 0.43f, 0.26f, 0f, 0.85f);
        AddBox(s, "Pallet_Block_R", 0.6f, 0.08f, 0f, 0.12f, 0.08f, 1.1f, 0.58f, 0.43f, 0.26f, 0f, 0.85f);

        int count = Math.Clamp(options.WorkpieceCount, 4, 16);
        int index = 0;
        int layer = 0;
        while (index < count)
        {
            for (int row = 0; row < 2 && index < count; row++)
            {
                for (int col = 0; col < 2 && index < count; col++)
                {
                    float x = (col == 0 ? -0.31f : 0.31f) + (layer % 2 == 0 ? 0f : 0.02f) + (float)(rng.NextDouble() - 0.5) * 0.04f;
                    float z = (row == 0 ? -0.26f : 0.26f) + (float)(rng.NextDouble() - 0.5) * 0.04f;
                    float y = 0.135f + 0.15f + layer * 0.30f;
                    float r = 0.72f, g = 0.55f, b = 0.34f;
                    if (index % 4 == 2) { r = 0.26f; g = 0.48f; b = 0.76f; }
                    else if (index % 4 == 3) { r = 0.82f; g = 0.80f; b = 0.76f; }
                    var carton = AddBox(s, $"Carton_{index:00}_Layer{layer}", x, y, z, 0.60f, 0.30f, 0.50f, r, g, b, 0.02f, 0.75f);
                    carton.RotationY = (float)(rng.NextDouble() - 0.5) * 4f;
                    index++;
                }
            }
            layer++;
        }
        if (options.IncludeDefects)
        {
            var tilt = AddBox(s, "Carton_Defect_Tilted", 0.31f, 0.135f + 0.15f + layer * 0.30f, -0.26f, 0.60f, 0.30f, 0.50f, 0.78f, 0.25f, 0.20f, 0.05f, 0.7f);
            tilt.RotationZ = 18f;
            tilt.RotationY = 12f;
        }
    }

    private static void BuildAssembly(SceneService s, IndustrialSceneOptions options)
    {
        AddFloor(s, 6f, 5f, 0.15f, 0.16f, 0.18f);
        AddBox(s, "Fixture_Base", 0f, 0.03f, 0f, 1.5f, 0.06f, 0.95f, 0.30f, 0.32f, 0.36f, 0.45f, 0.45f);
        float[] px = { -0.45f, -0.45f, 0.45f, 0.45f };
        float[] pz = { -0.24f, 0.24f, -0.24f, 0.24f };
        for (int i = 0; i < 4; i++)
            AddCylinder(s, $"Assembly_Pin_{i}", px[i], 0.19f, pz[i], 0.08f, 0.26f, 0.08f, 0.62f, 0.64f, 0.68f, 0.85f, 0.25f);
        var plate = AddBox(s, "Assembly_Plate", 0f, 0.275f, 0f, 1.15f, 0.05f, 0.62f, 0.22f, 0.46f, 0.86f, 0.55f, 0.35f);
        AddBox(s, "Assembly_Bracket", 0.26f, 0.35f, 0f, 0.28f, 0.10f, 0.34f, 0.55f, 0.57f, 0.60f, 0.7f, 0.35f);
        AddCylinder(s, "Assembly_Boss", -0.20f, 0.36f, 0f, 0.18f, 0.12f, 0.18f, 0.78f, 0.55f, 0.22f, 0.8f, 0.3f);
        if (options.IncludeDefects)
        {
            AddBox(s, "Assembly_Defect_Spacer", -0.47f, 0.245f, 0.24f, 0.10f, 0.09f, 0.10f, 0.82f, 0.16f, 0.14f, 0.2f, 0.5f);
            plate.RotationY = 0.5f;
        }
    }

    private static void BuildMeasurement(SceneService s, IndustrialSceneOptions options)
    {
        AddFloor(s, 6f, 5f, 0.15f, 0.16f, 0.18f);
        AddBox(s, "Granite_Plate", 0f, 0.025f, 0f, 1.9f, 0.05f, 1.15f, 0.20f, 0.21f, 0.24f, 0.15f, 0.55f);
        AddBox(s, "Gauge_StepA", -0.55f, 0.10f, 0f, 0.32f, 0.10f, 0.36f, 0.72f, 0.74f, 0.78f, 0.65f, 0.3f);
        AddBox(s, "Gauge_StepB", -0.15f, 0.15f, 0f, 0.32f, 0.20f, 0.36f, 0.66f, 0.68f, 0.72f, 0.65f, 0.3f);
        AddBox(s, "Gauge_StepC", 0.25f, 0.205f, 0f, 0.32f, 0.31f, 0.36f, 0.60f, 0.62f, 0.66f, 0.65f, 0.3f);
        AddCylinder(s, "Gauge_Pin", 0.60f, 0.175f, 0.20f, 0.12f, 0.25f, 0.12f, 0.74f, 0.55f, 0.24f, 0.8f, 0.28f);
        AddSphere(s, "Gauge_Boss", 0.60f, 0.15f, -0.22f, 0.20f, 0.20f, 0.20f, 0.58f, 0.60f, 0.64f, 0.75f, 0.3f);
        AddBox(s, "Gauge_SlotBlock", 0.62f, 0.09f, -0.02f, 0.22f, 0.08f, 0.16f, 0.35f, 0.36f, 0.40f, 0.5f, 0.4f);
        if (options.IncludeDefects)
        {
            AddSphere(s, "Gauge_Defect_Bump", -0.15f, 0.265f, 0.06f, 0.055f, 0.035f, 0.055f, 0.82f, 0.18f, 0.14f, 0.2f, 0.5f);
        }
    }

    private static void BuildSurfaceDefect(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        AddFloor(s, 5f, 4f, 0.14f, 0.15f, 0.17f);
        AddBox(s, "Test_Plate", 0f, 0.02f, 0f, 1.6f, 0.04f, 1.0f, 0.72f, 0.74f, 0.78f, 0.45f, 0.38f);
        var scratch1 = AddBox(s, "Surface_Scratch_1", -0.25f, 0.041f, 0.12f, 0.34f, 0.003f, 0.018f, 0.22f, 0.22f, 0.24f, 0.3f, 0.6f);
        scratch1.RotationY = 25f;
        var scratch2 = AddBox(s, "Surface_Scratch_2", 0.20f, 0.041f, -0.18f, 0.20f, 0.003f, 0.012f, 0.25f, 0.25f, 0.27f, 0.3f, 0.6f);
        scratch2.RotationY = -40f;
        AddCylinder(s, "Surface_Pit_1", 0.32f, 0.042f, 0.20f, 0.09f, 0.004f, 0.09f, 0.18f, 0.18f, 0.20f, 0.2f, 0.7f);
        AddCylinder(s, "Surface_Stain_1", -0.42f, 0.042f, -0.20f, 0.16f, 0.003f, 0.16f, 0.32f, 0.24f, 0.16f, 0f, 0.9f);
        if (options.IncludeDefects)
        {
            var extraScratch = AddBox(s, "Surface_Scratch_Defect", 0.02f + (float)(rng.NextDouble() - 0.5) * 0.1f, 0.041f, -0.02f, 0.24f, 0.004f, 0.022f, 0.16f, 0.16f, 0.18f, 0.3f, 0.6f);
            extraScratch.RotationY = 12f;
        }
    }

    // ---------- helpers ----------

    private static void AddFloor(SceneService s, float width, float depth, float r, float g, float b)
        => AddBox(s, "Factory_Floor", 0f, -0.05f, 0f, width, 0.1f, depth, r, g, b, 0f, 0.85f);

    private static SceneObjectViewModel AddBox(SceneService s, string name, float x, float y, float z,
        float sx, float sy, float sz, float r, float g, float b, float metallic = 0.08f, float roughness = 0.6f)
    {
        var vm = s.AddCube(name);
        vm.PositionX = x; vm.PositionY = y; vm.PositionZ = z;
        vm.ScaleX = sx; vm.ScaleY = sy; vm.ScaleZ = sz;
        SetMaterial(vm, r, g, b, metallic, roughness);
        return vm;
    }

    private static SceneObjectViewModel AddSphere(SceneService s, string name, float x, float y, float z,
        float sx, float sy, float sz, float r, float g, float b, float metallic = 0.08f, float roughness = 0.6f)
    {
        var vm = s.AddSphere(name);
        vm.PositionX = x; vm.PositionY = y; vm.PositionZ = z;
        vm.ScaleX = sx; vm.ScaleY = sy; vm.ScaleZ = sz;
        SetMaterial(vm, r, g, b, metallic, roughness);
        return vm;
    }

    private static SceneObjectViewModel AddCylinder(SceneService s, string name, float x, float y, float z,
        float sx, float sy, float sz, float r, float g, float b, float metallic = 0.08f, float roughness = 0.6f)
    {
        var vm = s.AddCylinder(name);
        vm.PositionX = x; vm.PositionY = y; vm.PositionZ = z;
        vm.ScaleX = sx; vm.ScaleY = sy; vm.ScaleZ = sz;
        SetMaterial(vm, r, g, b, metallic, roughness);
        return vm;
    }

    private static void SetMaterial(SceneObjectViewModel vm, float r, float g, float b, float metallic, float roughness)
    {
        var obj = vm.SceneObject;
        obj.Material ??= new Material();
        obj.Material.Albedo = new Vector4D<float>(r, g, b, 1f);
        obj.Material.Metallic = metallic;
        obj.Material.Roughness = roughness;
    }
}
