using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Helpers;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public static partial class IndustrialSceneGenerator
{
    // =====================================================================
    // Inspection Line
    // =====================================================================
    private static void BuildInspectionLine(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        BuildFloor(s, 15f, 11f, aisleLines: true, lineZ: 1.75f);
        BuildBackWall(s, frontZ: 2.75f, width: 15f, height: 4.2f);

        const float beltTop = 0.72f;
        const float beltW = 1.46f;

        // --- conveyor side channels, legs, braces ---
        var frame = new MeshBuilder();
        float[] legX = { -3.0f, -1.0f, 1.0f, 3.0f };
        foreach (float sz in new[] { -1f, 1f })
        {
            float z = sz * 0.80f;
            frame.AddBox(V(0, beltTop - 0.045f, z), V(7.2f, 0.17f, 0.07f), 0.012f);
            frame.AddBox(V(0, beltTop - 0.145f, z - sz * 0.035f), V(7.2f, 0.03f, 0.11f), 0.006f);
            frame.AddBox(V(0, beltTop + 0.048f, z + sz * 0.035f), V(7.2f, 0.03f, 0.11f), 0.006f);
            foreach (float lx in legX)
            {
                frame.AddBox(V(lx, (beltTop - 0.14f) * 0.5f, z), V(0.09f, beltTop - 0.14f, 0.09f), 0.012f);
                frame.AddBox(V(lx, 0.015f, z), V(0.24f, 0.03f, 0.24f), 0.008f);
                foreach (float bx in new[] { -0.085f, 0.085f })
                    foreach (float bz in new[] { -0.085f, 0.085f })
                        frame.AddPrismY(V(lx + bx, 0.052f, z + bz), 6, 0.022f, 0.024f, 15f);
            }
            frame.AddBar(V(-3.05f, 0.16f, z), V(3.05f, 0.16f, z), 0.055f, 0.055f, 0.008f);
            for (int i = 0; i < 3; i++)
            {
                float xa = legX[i], xb = legX[i + 1];
                frame.AddBar(V(xa, 0.13f, z), V(xb, beltTop - 0.18f, z), 0.04f, 0.04f, 0.007f);
            }
        }
        AddPart(s, "Conveyor_Frame", frame, Aluminum);

        var skirt = new MeshBuilder();
        foreach (float sz in new[] { -1f, 1f })
        {
            skirt.AddBox(V(0, beltTop - 0.075f, sz * 0.875f), V(6.9f, 0.20f, 0.022f), 0.006f);
            skirt.AddBox(V(0, beltTop - 0.24f, sz * 0.875f), V(6.9f, 0.05f, 0.018f), 0.004f);
        }
        AddPart(s, "Conveyor_Skirt", skirt, MachineBlue);

        // --- belt ---
        var belt = new MeshBuilder();
        belt.AddBox(V(0, beltTop - 0.028f, 0f), V(6.9f, 0.056f, beltW), 0.016f);
        AddPart(s, "Conveyor_Belt", belt, Belt);

        // --- end rollers ---
        var rollers = new MeshBuilder();
        foreach (float rx in new[] { -3.52f, 3.52f })
        {
            AddCylZ(rollers, rx, beltTop - 0.072f, 0f, 0.062f, beltW + 0.05f, 24, 0.01f);
            foreach (float sz in new[] { -1f, 1f })
                AddCylZ(rollers, rx, beltTop - 0.072f, sz * (beltW * 0.5f + 0.042f), 0.036f, 0.03f, 16, 0.005f);
        }
        AddPart(s, "Conveyor_Rollers", rollers, SteelLight);

        // --- drive unit (gearbox + finned motor) at the left end ---
        var drive = new MeshBuilder();
        drive.AddBox(V(-3.22f, beltTop - 0.10f, 0.96f), V(0.30f, 0.26f, 0.24f), 0.022f);
        AddCylX(drive, -3.58f, beltTop - 0.10f, 0.96f, 0.105f, 0.44f, 22, 0.018f);
        foreach (float fx in new[] { -3.44f, -3.51f, -3.58f, -3.65f })
            AddCylX(drive, fx, beltTop - 0.10f, 0.96f, 0.122f, 0.018f, 22, 0.004f);
        AddCylX(drive, -3.83f, beltTop - 0.10f, 0.96f, 0.092f, 0.06f, 20, 0.014f);
        AddPart(s, "Conveyor_Drive", drive, MachineGrey);

        // --- yellow guide rails above belt ---
        var guides = new MeshBuilder();
        foreach (float gz in new[] { -0.58f, 0.58f })
        {
            float sgn = MathF.Sign(gz);
            guides.AddBox(V(0, beltTop + 0.085f, gz), V(4.4f, 0.055f, 0.03f), 0.008f);
            foreach (float gx in new[] { -1.6f, 0f, 1.6f })
            {
                guides.AddBox(V(gx, beltTop + 0.035f, gz + sgn * 0.055f), V(0.04f, 0.03f, 0.12f), 0.005f);
                guides.AddBox(V(gx, beltTop + 0.02f, gz + sgn * 0.105f), V(0.04f, 0.09f, 0.03f), 0.005f);
            }
        }
        AddPart(s, "Conveyor_Guides", guides, SafetyYellow);

        // --- gantry with vision camera + ring light (behind belt) ---
        const float gz0 = 1.08f;
        var gantry = new MeshBuilder();
        foreach (float gx in new[] { -1.7f, 1.7f })
        {
            gantry.AddBox(V(gx, 1.08f, gz0), V(0.09f, 2.16f, 0.09f), 0.015f);
            gantry.AddBox(V(gx, 0.02f, gz0), V(0.26f, 0.04f, 0.26f), 0.01f);
            foreach (float bx in new[] { -0.09f, 0.09f })
                foreach (float bz in new[] { -0.09f, 0.09f })
                    gantry.AddPrismY(V(gx + bx, 0.052f, gz0 + bz), 6, 0.022f, 0.024f, 15f);
            float sgn = MathF.Sign(gx);
            gantry.AddBar(V(gx + sgn * 0.02f, 1.88f, gz0), V(gx - sgn * 0.28f, 2.10f, gz0), 0.035f, 0.05f, 0.006f);
        }
        gantry.AddBox(V(0, 2.15f, gz0), V(3.7f, 0.10f, 0.10f), 0.016f);
        gantry.AddBox(V(0, 1.55f, gz0), V(3.4f, 0.055f, 0.055f), 0.01f);
        gantry.AddBox(V(0, 2.15f, gz0 - 0.07f), V(0.24f, 0.14f, 0.09f), 0.015f);
        gantry.AddBox(V(0, 2.08f, gz0 - 0.28f), V(0.06f, 0.06f, 0.50f), 0.012f);
        gantry.AddBox(V(0, 1.98f, gz0 - 0.52f), V(0.05f, 0.20f, 0.05f), 0.01f);
        AddPart(s, "Gantry_Frame", gantry, Aluminum);

        const float camZ = gz0 - 0.52f;
        var cam = new MeshBuilder();
        cam.AddBox(V(0, 1.82f, camZ), V(0.20f, 0.15f, 0.17f), 0.02f);
        cam.AddCylinder(V(0, 1.715f, camZ), 0.052f, 0.12f, 20, 0.01f);
        cam.AddBox(V(0, 1.88f, camZ + 0.10f), V(0.08f, 0.06f, 0.06f), 0.01f);
        AddPart(s, "Inspection_Camera", cam, SteelDark);

        var ring = new MeshBuilder();
        ring.AddTorus(V(0, 1.70f, camZ), 0.11f, 0.022f, 24, 10);
        AddPart(s, "Inspection_RingLight", ring, SteelLight);

        var leds = new MeshBuilder();
        leds.AddTube(V(0, 1.686f, camZ), 0.10f, 0.068f, 0.02f, 24);
        AddPart(s, "Inspection_RingLight_LED", leds, LampLit);

        var lens = new MeshBuilder();
        lens.AddCylinder(V(0, 1.648f, camZ), 0.036f, 0.01f, 16);
        AddPart(s, "Inspection_LensGlass", lens, GlassDark);

        var camCable = new MeshBuilder();
        camCable.AddTubePath(new[]
        {
            V(0, 1.90f, camZ + 0.11f), V(0, 2.06f, camZ + 0.16f), V(0, 2.22f, gz0 - 0.32f),
            V(0.06f, 2.245f, gz0 - 0.05f), V(1.55f, 2.245f, gz0), V(1.71f, 2.18f, gz0 + 0.06f),
            V(1.73f, 1.20f, gz0 + 0.065f), V(1.73f, 0.10f, gz0 + 0.065f), V(1.95f, 0.03f, gz0 + 0.14f),
            V(3.3f, 0.03f, 1.80f), V(3.9f, 0.03f, 1.62f)
        }, 0.018f, 8);
        AddPart(s, "Inspection_CameraCable", camCable, Rubber);

        // --- safety light curtain / sensor pair in front of the belt ---
        var sensorPosts = new MeshBuilder();
        var sensorHeads = new MeshBuilder();
        foreach (float sx in new[] { -1.55f, 1.55f })
        {
            sensorPosts.AddBox(V(sx, 0.48f, -0.98f), V(0.05f, 0.96f, 0.05f), 0.008f);
            sensorPosts.AddBox(V(sx, 0.015f, -0.98f), V(0.16f, 0.03f, 0.16f), 0.006f);
            sensorHeads.AddBox(V(sx - MathF.Sign(sx) * 0.045f, 0.86f, -0.98f), V(0.06f, 0.11f, 0.05f), 0.01f);
        }
        AddPart(s, "Safety_LightCurtain_Posts", sensorPosts, Aluminum);
        AddPart(s, "Safety_LightCurtain_Heads", sensorHeads, Anodized);

        // --- control cabinet with stack light ---
        BuildControlCabinet(s, 4.15f, 1.55f, yawDeg: -8f);
        BuildStackLight(s, 4.13f, 1.785f, 1.52f);

        // --- e-stop station near conveyor ---
        var estopPost = new MeshBuilder();
        estopPost.AddBox(V(3.72f, 0.55f, 1.05f), V(0.06f, 1.10f, 0.06f), 0.008f);
        estopPost.AddBox(V(3.72f, 0.02f, 1.05f), V(0.20f, 0.04f, 0.20f), 0.008f);
        AddPart(s, "Estop_Post", estopPost, SteelDark);
        var estopBox = new MeshBuilder();
        estopBox.AddBox(V(3.72f, 1.14f, 0.99f), V(0.14f, 0.18f, 0.08f), 0.012f);
        AddPart(s, "Estop_Station", estopBox, SafetyYellow);
        var estopBtn = new MeshBuilder();
        AddCylZ(estopBtn, 3.72f, 1.16f, 0.945f, 0.042f, 0.035f, 18, 0.012f);
        AddPart(s, "Estop_Button", estopBtn, Red);

        // --- robot behind the conveyor, reaching over the belt ---
        BuildRobot(s, -3.95f, 1.05f, yawDeg: 38f, scale: 1.28f);

        // --- safety fencing along the back corners ---
        BuildFenceRun(s, "Safety_Fence_BackLeft", V(-4.9f, 0, 2.15f), V(-2.1f, 0, 2.15f), 1.55f);
        BuildFenceRun(s, "Safety_Fence_BackRight", V(2.2f, 0, 2.15f), V(4.9f, 0, 2.15f), 1.55f);

        // --- output totes at both conveyor ends ---
        BuildToteBin(s, "Bin_OK", 4.45f, -0.05f, 12f, Green, 0.9f, 0.72f, 0.52f);
        BuildToteBin(s, "Bin_NG", -4.15f, -0.48f, -10f, Red, 0.9f, 0.72f, 0.52f);

        // --- workpieces on the belt ---
        int count = Math.Clamp(options.WorkpieceCount, 3, 12);
        float[] xs = { 2.85f, 2.05f, 1.25f, 0.45f, -0.35f, -1.10f, -1.85f, 2.45f, 0.85f, 0.05f, 1.65f, -0.75f };
        for (int i = 0; i < count; i++)
        {
            float x = xs[i % xs.Length] + (float)(rng.NextDouble() - 0.5) * 0.12f;
            float z = (float)(rng.NextDouble() - 0.5) * 0.10f;
            int kind = i % 5;
            if (kind == 0)
                BuildRedBoxWorkpiece(s, $"WP_Red_Box_{i:00}", x, beltTop, z, rng);
            else if (kind == 1)
                BuildGreenValveWorkpiece(s, $"WP_Green_Sphere_{i:00}", x, beltTop, z, rng);
            else if (kind == 2)
                BuildBlueDrumWorkpiece(s, $"WP_Blue_Drum_{i:00}", x, beltTop, z, rng);
            else if (kind == 3)
                BuildCartonWorkpiece(s, $"WP_Carton_{i:00}", x, beltTop, z, rng);
            else if (options.IncludeDefects)
                BuildDefectBoxWorkpiece(s, $"WP_Defect_Box_{i:00}", $"WP_Defect_Marker_{i:00}", x, beltTop, z, rng);
            else
                BuildCartonWorkpiece(s, $"WP_Carton_{i:00}", x, beltTop, z, rng);
        }
    }

    // =====================================================================
    // Bin Picking
    // =====================================================================
    private static void BuildBinPicking(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        BuildFloor(s, 8f, 7f, aisleLines: false);
        BuildBackWall(s, frontZ: 2.25f, width: 8f, height: 3.5f, windows: false, columnSpacing: 2.8f);
        BuildFenceRun(s, "Safety_Fence", V(-2.0f, 0, 1.72f), V(2.0f, 0, 1.72f), 1.55f);
        BuildControlCabinet(s, 1.80f, 1.15f, yawDeg: -18f);
        BuildStackLight(s, 1.75f, 1.785f, 1.12f);

        // large steel picking bin
        BuildToteBin(s, "Bin_Main", 0f, 0f, 0f, MachineBlue, 1.8f, 1.25f, 0.46f);

        // robot reaching in from the right side
        BuildRobot(s, -1.60f, 0.42f, yawDeg: 12f);

        int count = Math.Clamp(options.WorkpieceCount, 4, 18);
        float innerFloor = 0.05f;
        const float partScale = 1.24f;

        SceneObjectViewModel FinishPart(SceneObjectViewModel vm)
        {
            vm.ScaleX = partScale;
            vm.ScaleY = partScale;
            vm.ScaleZ = partScale;
            return vm;
        }

        for (int i = 0; i < count; i++)
        {
            float angle = 2f * MathF.PI * i * 0.618f + (float)rng.NextDouble() * 0.5f;
            float radius = 0.12f + 0.52f * MathF.Sqrt((i + 1f) / count);
            float x = Math.Clamp(MathF.Cos(angle) * radius * 1.05f, -0.58f, 0.58f);
            float z = Math.Clamp(MathF.Sin(angle) * radius * 0.60f, -0.32f, 0.32f);
            float lift = (i % 3) * 0.045f + (float)rng.NextDouble() * 0.02f + Math.Clamp(-z, 0f, 0.32f) * 0.30f;
            int kind = i % 5;

            if (kind == 0)
            {
                var mb = new MeshBuilder();
                mb.AddLathe(new List<(float, float)>
                {
                    (0f, -0.135f), (0.034f, -0.135f), (0.038f, -0.128f), (0.038f, -0.055f),
                    (0.056f, -0.050f), (0.056f, -0.025f), (0.038f, -0.020f), (0.038f, 0.040f),
                    (0.030f, 0.075f), (0.030f, 0.100f), (0.025f, 0.128f), (0.020f, 0.135f), (0f, 0.135f)
                }, 22);
                FinishPart(AddPart(s, $"Part_{i:00}_SteelShaft", mb, SteelLight,
                    x, innerFloor + 0.062f * partScale + lift, z,
                    rotX: 90f + (float)(rng.NextDouble() - 0.5) * 14f,
                    rotY: (float)rng.NextDouble() * 360f,
                    rotZ: (float)(rng.NextDouble() - 0.5) * 24f));
            }
            else if (kind == 1)
            {
                var mb = new MeshBuilder();
                mb.AddBox(V(0, 0, 0), V(0.23f, 0.095f, 0.16f), 0.012f);
                mb.AddBox(V(0, 0.055f, 0), V(0.11f, 0.024f, 0.085f), 0.006f);
                var root = FinishPart(AddPart(s, $"Part_{i:00}_BrassBlock", mb, Brass,
                    x, innerFloor + 0.05f * partScale + lift, z,
                    rotX: (float)(rng.NextDouble() - 0.5) * 26f,
                    rotY: (float)rng.NextDouble() * 360f,
                    rotZ: (float)(rng.NextDouble() - 0.5) * 26f));

                var bores = new MeshBuilder();
                bores.AddCylinder(V(0.065f, 0.0485f, 0.03f), 0.026f, 0.004f, 16);
                bores.AddCylinder(V(-0.065f, 0.0485f, -0.03f), 0.026f, 0.004f, 16);
                bores.AddCylinder(V(0f, 0.0685f, 0f), 0.022f, 0.004f, 16);
                AddChild(s, root, $"Part_{i:00}_Bores", bores, Rubber);
            }
            else if (kind == 2)
            {
                var mb = new MeshBuilder();
                mb.AddSphere(V(0, 0, 0), 0.095f, 20, 14);
                FinishPart(AddPart(s, $"Part_{i:00}_BlueBall", mb, BlueAnodized,
                    x, innerFloor + 0.095f * partScale + lift, z, rotY: (float)rng.NextDouble() * 360f));
            }
            else if (kind == 3)
            {
                var mb = new MeshBuilder();
                mb.AddPrismY(V(0, 0, 0), 6, 0.09f, 0.068f, (float)rng.NextDouble() * 60f);
                var root = FinishPart(AddPart(s, $"Part_{i:00}_HexNut", mb, SteelPolished,
                    x, innerFloor + 0.036f * partScale + lift, z,
                    rotX: (float)(rng.NextDouble() - 0.5) * 18f,
                    rotY: (float)rng.NextDouble() * 360f,
                    rotZ: (float)(rng.NextDouble() - 0.5) * 18f));
                var bores = new MeshBuilder();
                bores.AddCylinder(V(0, 0.034f, 0), 0.042f, 0.006f, 18);
                bores.AddCylinder(V(0, -0.034f, 0), 0.042f, 0.006f, 18);
                AddChild(s, root, $"Part_{i:00}_NutBore", bores, Rubber);
            }
            else
            {
                var mb = new MeshBuilder();
                mb.AddTube(V(0, 0, 0), 0.088f, 0.054f, 0.115f, 22);
                mb.AddTorus(V(0, 0.04f, 0), 0.089f, 0.008f, 20, 8);
                bool lying = rng.NextDouble() < 0.45;
                FinishPart(AddPart(s, $"Part_{i:00}_Bushing", mb, Copper,
                    x, innerFloor + (lying ? 0.08f : 0.06f) * partScale + lift, z,
                    rotX: lying ? 75f + (float)(rng.NextDouble() - 0.5) * 30f : (float)(rng.NextDouble() - 0.5) * 14f,
                    rotY: (float)rng.NextDouble() * 360f,
                    rotZ: lying ? (float)(rng.NextDouble() - 0.5) * 24f : 0f));
            }
        }

        if (options.IncludeDefects)
        {
            var mb = new MeshBuilder();
            mb.AddBox(V(0, 0, 0), V(0.24f, 0.12f, 0.17f), 0.012f);
            mb.AddBox(V(0.09f, 0.065f, 0.05f), V(0.07f, 0.02f, 0.07f), 0.004f);
            var root = AddPart(s, "Part_Defect_MissingHole", mb, RedDark, 0.24f, 0.215f, -0.13f, rotX: -10f, rotY: 35f, rotZ: 8f);
            root.ScaleX = 1.15f; root.ScaleY = 1.15f; root.ScaleZ = 1.15f;
            var hole = new MeshBuilder();
            hole.AddCylinder(V(-0.055f, 0.061f, 0.02f), 0.032f, 0.004f, 18);
            AddChild(s, root, "Part_Defect_Bore", hole, Rubber);
        }
    }

    // =====================================================================
    // Palletizing
    // =====================================================================
    private static void BuildPalletizing(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        BuildFloor(s, 10f, 8f, aisleLines: true, lineZ: 2.0f);
        BuildBackWall(s, frontZ: 2.70f, width: 10f, height: 4.0f);

        // yellow/black hazard border around the pallet station
        var hazardYellow = new MeshBuilder();
        var hazardDark = new MeshBuilder();
        void HazardBar(float x0, float z0, float x1, float z1)
        {
            float dx = x1 - x0, dz = z1 - z0;
            float len = MathF.Sqrt(dx * dx + dz * dz);
            int segs = Math.Max(1, (int)MathF.Round(len / 0.20f));
            for (int i = 0; i < segs; i++)
            {
                float t0 = i / (float)segs, t1 = (i + 1) / (float)segs;
                float mx = x0 + dx * (t0 + t1) * 0.5f, mz = z0 + dz * (t0 + t1) * 0.5f;
                var target = i % 2 == 0 ? hazardYellow : hazardDark;
                if (MathF.Abs(dx) >= MathF.Abs(dz))
                    target.AddBox(V(mx, 0.003f, mz), V(len / segs, 0.005f, 0.075f));
                else
                    target.AddBox(V(mx, 0.003f, mz), V(0.075f, 0.005f, len / segs));
            }
        }
        HazardBar(-1.05f, -0.80f, 1.05f, -0.80f);
        HazardBar(-1.05f, 0.80f, 1.05f, 0.80f);
        HazardBar(-1.05f, -0.80f, -1.05f, 0.80f);
        HazardBar(1.05f, -0.80f, 1.05f, 0.80f);
        var hazardRoot = AddPart(s, "Floor_HazardZone", hazardYellow, SafetyYellow);
        AddChild(s, hazardRoot, "Floor_HazardZone_Dark", hazardDark, HazardDark);

        // main pallet + spare pallets stacked at the back left
        BuildPallet(s, "Pallet_Base", 0f, 0f);
        for (int i = 0; i < 3; i++)
            BuildPallet(s, $"Pallet_Spare_{i}", 2.25f, 1.05f, yawDeg: 5f + i * 2f, y: i * 0.148f);

        // cartons on the pallet
        int count = Math.Clamp(options.WorkpieceCount, 4, 16);
        int index = 0, layer = 0;
        while (index < count)
        {
            for (int row = 0; row < 2 && index < count; row++)
            {
                for (int col = 0; col < 2 && index < count; col++)
                {
                    float x = (col == 0 ? -0.285f : 0.285f) + (float)(rng.NextDouble() - 0.5) * 0.03f;
                    float z = (row == 0 ? -0.245f : 0.245f) + (float)(rng.NextDouble() - 0.5) * 0.03f;
                    float bottom = 0.144f + layer * 0.36f;
                    Mat mat = index % 4 == 2 ? CartonBlue : index % 4 == 3 ? CartonWhite : CartonBrown;
                    BuildCarton(s, $"Carton_{index:00}_Layer{layer}", x, bottom, z, 0.54f, 0.36f, 0.46f, mat,
                        yawDeg: (float)(rng.NextDouble() - 0.5) * 5f, withLabel: true);
                    index++;
                }
            }
            layer++;
        }
        if (options.IncludeDefects)
        {
            float top = 0.144f + layer * 0.36f;
            BuildCarton(s, "Carton_Defect_Tilted", 0.26f, top - 0.025f, -0.22f, 0.54f, 0.36f, 0.46f, CartonDamaged,
                yawDeg: 14f, tiltZDeg: 14f, tiltXDeg: -6f, withLabel: true);
        }

        // infeed roller conveyor behind the pallet
        const float convZ = 1.50f, convTop = 0.58f;
        var convFrame = new MeshBuilder();
        foreach (float fx in new[] { -1.9f, 1.9f })
            foreach (float fz in new[] { -0.42f, 0.42f })
            {
                convFrame.AddBox(V(fx, (convTop - 0.14f) * 0.5f, convZ + fz), V(0.07f, convTop - 0.14f, 0.07f), 0.01f);
                convFrame.AddBox(V(fx, 0.02f, convZ + fz), V(0.20f, 0.04f, 0.20f), 0.008f);
            }
        foreach (float fz in new[] { -0.45f, 0.45f })
        {
            convFrame.AddBox(V(0, convTop - 0.06f, convZ + fz), V(4.1f, 0.12f, 0.06f), 0.012f);
            convFrame.AddBox(V(0, 0.18f, convZ + fz), V(4.0f, 0.05f, 0.05f), 0.008f);
            convFrame.AddBar(V(-1.9f, 0.14f, convZ + fz), V(-0.35f, convTop - 0.16f, convZ + fz), 0.035f, 0.035f, 0.006f);
            convFrame.AddBar(V(1.9f, 0.14f, convZ + fz), V(0.35f, convTop - 0.16f, convZ + fz), 0.035f, 0.035f, 0.006f);
        }
        AddPart(s, "Infeed_Conveyor_Frame", convFrame, SteelMid);

        var convRollers = new MeshBuilder();
        for (int i = 0; i < 15; i++)
        {
            float rx = -1.85f + i * (3.7f / 14f);
            AddCylZ(convRollers, rx, convTop, convZ, 0.042f, 0.86f, 16, 0.006f);
        }
        AddPart(s, "Infeed_Conveyor_Rollers", convRollers, SteelLight);

        BuildCarton(s, "Carton_Infeed_0", -0.70f, convTop + 0.045f, convZ, 0.52f, 0.34f, 0.44f, CartonBrown, yawDeg: 3f);
        BuildCarton(s, "Carton_Infeed_1", 0.38f, convTop + 0.045f, convZ + 0.02f, 0.50f, 0.32f, 0.42f, CartonBlue, yawDeg: -4f);

        // robot beside the pallet
        BuildRobot(s, -1.95f, 0.52f, yawDeg: 16f);

        // control cabinet + stack light
        BuildControlCabinet(s, 2.55f, 1.85f, yawDeg: -6f);
        BuildStackLight(s, 2.53f, 1.785f, 1.82f);

        // safety fence behind the robot
        BuildFenceRun(s, "Safety_Fence_A", V(-3.35f, 0, 1.95f), V(-0.95f, 0, 1.95f), 1.55f);
    }
}
