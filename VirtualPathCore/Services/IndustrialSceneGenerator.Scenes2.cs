using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Services;

public static partial class IndustrialSceneGenerator
{
    // =====================================================================
    // Assembly
    // =====================================================================
    private static void BuildAssembly(SceneService s, IndustrialSceneOptions options)
    {
        BuildFloor(s, 7f, 6f, aisleLines: false);
        BuildBackWall(s, frontZ: 1.95f, width: 7f, height: 3.2f, windows: false, columnSpacing: 2.4f);

        // ---- cast machine base ----
        const float baseTop = 0.10f;
        var baseMb = new MeshBuilder();
        baseMb.AddBox(V(0, baseTop * 0.5f, 0), V(1.72f, baseTop, 1.12f), 0.02f);
        foreach (float bx in new[] { -0.74f, 0.74f })
            foreach (float bz in new[] { -0.47f, 0.47f })
                baseMb.AddPrismY(V(bx, baseTop + 0.004f, bz), 6, 0.03f, 0.022f, 15f);
        // feet
        foreach (float fx in new[] { -0.68f, 0.68f })
            foreach (float fz in new[] { -0.42f, 0.42f })
                baseMb.AddCylinder(V(fx, 0.012f, fz), 0.07f, 0.028f, 18, 0.006f);
        AddPart(s, "Fixture_Base", baseMb, MachineGrey);

        // ---- aluminum tooling plate with hole grid ----
        const float toolingTop = 0.135f;
        var toolingMb = new MeshBuilder();
        toolingMb.AddBox(V(0, 0.10f + 0.0175f, 0), V(1.42f, 0.035f, 0.90f), 0.008f);
        var fixturePlate = AddPart(s, "Fixture_Plate", toolingMb, Aluminum);

        var holes = new MeshBuilder();
        for (int ix = -3; ix <= 3; ix++)
        {
            for (int iz = -2; iz <= 2; iz++)
            {
                float hx = ix * 0.19f, hz = iz * 0.19f;
                // skip positions under the big pins
                if (Math.Abs(Math.Abs(hx) - 0.46f) < 0.10f && Math.Abs(Math.Abs(hz) - 0.25f) < 0.10f) continue;
                holes.AddCylinder(V(hx, toolingTop + 0.0006f, hz), 0.014f, 0.0034f, 12);
            }
        }
        AddChild(s, fixturePlate, "Fixture_MountingHoles", holes, SteelDark);

        // ---- four precision locator pins ----
        float[] px = { -0.46f, -0.46f, 0.46f, 0.46f };
        float[] pz = { -0.25f, 0.25f, -0.25f, 0.25f };
        for (int i = 0; i < 4; i++)
        {
            var pin = new MeshBuilder();
            pin.AddLathe(new List<(float, float)>
            {
                (0f, 0f), (0.060f, 0f), (0.060f, 0.022f), (0.042f, 0.022f), (0.042f, 0.075f),
                (0.034f, 0.075f), (0.034f, 0.235f), (0.024f, 0.250f), (0f, 0.250f)
            }, 22);
            AddPart(s, $"Assembly_Pin_{i}", pin, SteelPolished, px[i], toolingTop, pz[i]);
        }

        // ---- blue anodized workpiece plate resting on the pin collars ----
        const float plateCenterY = 0.228f;
        const float plateHalf = 0.018f;
        float plateTopY = plateCenterY + plateHalf;
        var plateMb = new MeshBuilder();
        plateMb.AddBox(V(0, 0, 0), V(1.08f, 0.036f, 0.58f), 0.008f);

        float plateRotX = 0f, plateRotZ = 0f, plateY = plateCenterY;
        if (options.IncludeDefects)
        {
            plateRotZ = -3.6f;
            plateRotX = 0.6f;
            plateY = 0.245f;
            plateTopY = plateY + plateHalf;

            var spacer = new MeshBuilder();
            spacer.AddBox(V(0, 0.06f, 0), V(0.10f, 0.12f, 0.10f), 0.01f);
            AddPart(s, "Assembly_Defect_Spacer", spacer, Red, -0.44f, 0.135f, -0.22f, rotY: 8f);
        }

        var plate = AddPart(s, "Assembly_Plate", plateMb, BlueAnodized, 0f, plateY, 0f, rotX: plateRotX, rotZ: plateRotZ);

        // cut-outs / bore rings on the plate top (local to the plate centre)
        var cut = new MeshBuilder();
        cut.AddBox(V(-0.16f, 0.0192f, -0.02f), V(0.36f, 0.0034f, 0.20f));
        cut.AddCylinder(V(-0.16f, 0.0194f, 0.17f), 0.036f, 0.0036f, 18);
        foreach (float sx in new[] { -1f, 1f })
            foreach (float sz in new[] { -1f, 1f })
                cut.AddCylinder(V(sx * 0.46f, 0.0194f, sz * 0.25f), 0.047f, 0.0038f, 20);
        cut.AddCylinder(V(0.36f, 0.0194f, 0.17f), 0.030f, 0.0036f, 16);
        cut.AddCylinder(V(0.36f, 0.0194f, -0.17f), 0.030f, 0.0036f, 16);
        AddChild(s, plate, "Assembly_Plate_Cutouts", cut, SteelDark);

        // ---- machined L-bracket with gussets and bolts ----
        var bracket = new MeshBuilder();
        bracket.AddBox(V(0, 0.0125f, 0), V(0.30f, 0.025f, 0.26f), 0.006f);
        bracket.AddBox(V(0.1375f, 0.12f, 0), V(0.025f, 0.215f, 0.26f), 0.006f);
        bracket.AddBar(V(0.115f, 0.03f, 0.085f), V(0.130f, 0.175f, 0.085f), 0.022f, 0.035f, 0.004f);
        bracket.AddBar(V(0.115f, 0.03f, -0.085f), V(0.130f, 0.175f, -0.085f), 0.022f, 0.035f, 0.004f);
        foreach (float bz in new[] { -0.085f, 0.085f })
        {
            bracket.AddPrismY(V(-0.10f, 0.030f, bz), 6, 0.02f, 0.014f, 15f);
            AddCylX(bracket, 0.122f, 0.135f, bz, 0.019f, 0.016f, 12, 0.003f);
        }
        AddPart(s, "Assembly_Bracket", bracket, SteelLight, 0.22f, plateTopY, 0f);

        // ---- brass flanged bushing ----
        var boss = new MeshBuilder();
        boss.AddLathe(new List<(float, float)>
        {
            (0f, 0f), (0.095f, 0f), (0.095f, 0.024f), (0.070f, 0.024f), (0.070f, 0.105f),
            (0.050f, 0.105f), (0.050f, 0.030f), (0f, 0.030f)
        }, 24);
        AddPart(s, "Assembly_Boss", boss, Brass, -0.24f, plateTopY, 0.03f);

        // ---- two hold-down toggle clamps on the tooling plate ----
        for (int i = 0; i < 2; i++)
        {
            float cx = i == 0 ? 0.42f : -0.42f;
            float cz = i == 0 ? -0.385f : 0.385f;
            float yaw = i == 0 ? 0f : 180f;
            var clampDark = new MeshBuilder();
            clampDark.AddBox(V(0, 0.0175f, 0), V(0.075f, 0.035f, 0.11f), 0.008f);
            clampDark.AddBox(V(0, 0.085f, 0.015f), V(0.045f, 0.17f, 0.05f), 0.008f);
            clampDark.AddBar(V(0, 0.165f, 0.02f), V(0, 0.15f, 0.165f), 0.04f, 0.032f, 0.006f);
            clampDark.AddPrismY(V(0, 0.19f, 0.015f), 6, 0.024f, 0.02f, 15f);
            var clamp = AddPart(s, $"Assembly_Clamp_{i}", clampDark, SteelDark, cx, toolingTop, cz, rotY: yaw);

            var clampPad = new MeshBuilder();
            clampPad.AddCylinder(V(0, 0.123f, 0.145f), 0.027f, 0.038f, 16, 0.006f);
            AddCylX(clampPad, 0.032f, 0.158f, 0.145f, 0.012f, 0.05f, 10, 0.003f);
            AddChild(s, clamp, $"{GetClampName(i)}_Pad", clampPad, SteelLight);

            var handle = new MeshBuilder();
            handle.AddBar(V(0, 0.17f, 0.015f), V(0, 0.265f, -0.10f), 0.024f, 0.028f, 0.006f);
            AddChild(s, clamp, $"{GetClampName(i)}_Handle", handle, Red);
        }

        // ---- small parts tray with spare pins ----
        var tray = new MeshBuilder();
        tray.AddBox(V(0, 0.012f, 0), V(0.30f, 0.024f, 0.20f), 0.008f);
        tray.AddBox(V(0, 0.036f, 0.088f), V(0.30f, 0.032f, 0.018f), 0.006f);
        tray.AddBox(V(0, 0.036f, -0.088f), V(0.30f, 0.032f, 0.018f), 0.006f);
        tray.AddBox(V(0.142f, 0.036f, 0), V(0.018f, 0.032f, 0.19f), 0.006f);
        tray.AddBox(V(-0.142f, 0.036f, 0), V(0.018f, 0.032f, 0.19f), 0.006f);
        AddPart(s, "Assembly_PartsTray", tray, Anodized, 0.60f, toolingTop, 0.50f);
        var spare = new MeshBuilder();
        for (int i = 0; i < 3; i++)
        {
            float ox = (i - 1) * 0.06f;
            float oz = (i - 1) * 0.045f;
            spare.AddLathe(new List<(float, float)>
            {
                (0f, 0f), (0.026f, 0f), (0.026f, 0.03f), (0.018f, 0.03f), (0.018f, 0.13f), (0.012f, 0.14f), (0f, 0.14f)
            }, 16, MeshBuilder.Rigid(0.60f + ox - 0.07f, toolingTop + 0.024f, 0.50f + oz, rollDeg: -90f));
        }
        AddPart(s, "Assembly_SpareBushings", spare, Brass);
    }

    private static string GetClampName(int index) => index == 0 ? "Assembly_Clamp_0" : "Assembly_Clamp_1";

    // =====================================================================
    // Measurement
    // =====================================================================
    private static void BuildMeasurement(SceneService s, IndustrialSceneOptions options)
    {
        BuildFloor(s, 7f, 6f, aisleLines: false);
        BuildBackWall(s, frontZ: 1.95f, width: 7f, height: 3.2f, windows: false, columnSpacing: 2.4f);

        // ---- steel stand for the granite plate ----
        const float plateBottom = 0.80f;
        const float plateTop = 0.92f;
        var stand = new MeshBuilder();
        foreach (float lx in new[] { -0.88f, 0.88f })
            foreach (float lz in new[] { -0.52f, 0.52f })
            {
                stand.AddBox(V(lx, 0.36f, lz), V(0.09f, 0.72f, 0.09f), 0.012f);
                stand.AddBox(V(lx, 0.015f, lz), V(0.17f, 0.03f, 0.17f), 0.006f);
            }
        foreach (float lz in new[] { -0.52f, 0.52f })
            stand.AddBox(V(0, plateBottom - 0.045f, lz), V(1.90f, 0.09f, 0.07f), 0.012f);
        foreach (float lx in new[] { -0.88f, 0f, 0.88f })
            stand.AddBox(V(lx, plateBottom - 0.045f, 0), V(0.07f, 0.09f, 1.10f), 0.012f);
        stand.AddBox(V(0, 0.21f, 0), V(1.80f, 0.035f, 1.05f), 0.01f);
        foreach (float lz in new[] { -0.52f, 0.52f })
            stand.AddBar(V(-0.88f, 0.07f, lz), V(0.88f, 0.62f, lz), 0.035f, 0.035f, 0.006f);
        AddPart(s, "Granite_Stand", stand, MachineGrey);

        // ---- granite surface plate ----
        var granite = new MeshBuilder();
        granite.AddBox(V(0, 0.06f, 0), V(2.0f, 0.12f, 1.30f), 0.022f);
        var plate = AddPart(s, "Granite_Plate", granite, Granite, 0f, plateBottom, 0f);

        var inserts = new MeshBuilder();
        foreach (float ix in new[] { -0.90f, 0.90f })
            foreach (float iz in new[] { -0.56f, 0.56f })
                inserts.AddCylinder(V(ix, 0.0608f, iz), 0.022f, 0.003f, 16);
        AddChild(s, plate, "Granite_InsertThreads", inserts, SteelPolished);

        // ---- steel gauge blocks (staircase) ----
        var stepA = new MeshBuilder();
        stepA.AddBox(V(0, 0, 0), V(0.34f, 0.10f, 0.38f), 0.006f);
        AddPart(s, "Gauge_StepA", stepA, SteelPolished, -0.53f, plateTop + 0.05f, 0.02f);

        var stepB = new MeshBuilder();
        stepB.AddBox(V(0, 0, 0), V(0.34f, 0.20f, 0.38f), 0.006f);
        AddPart(s, "Gauge_StepB", stepB, SteelPolished, -0.18f, plateTop + 0.10f, 0.02f);

        var stepC = new MeshBuilder();
        stepC.AddBox(V(0, 0, 0), V(0.34f, 0.31f, 0.38f), 0.006f);
        AddPart(s, "Gauge_StepC", stepC, SteelPolished, 0.17f, plateTop + 0.155f, 0.02f);

        // ---- precision pin ----
        var pin = new MeshBuilder();
        pin.AddLathe(new List<(float, float)>
        {
            (0f, 0f), (0.095f, 0f), (0.095f, 0.022f), (0.050f, 0.022f), (0.050f, 0.22f),
            (0.040f, 0.25f), (0.035f, 0.265f), (0f, 0.265f)
        }, 24);
        AddPart(s, "Gauge_Pin", pin, SteelPolished, 0.64f, plateTop, 0.24f);

        // ---- precision sphere ----
        var boss = new MeshBuilder();
        boss.AddSphere(V(0, 0, 0), 0.105f, 24, 16);
        AddPart(s, "Gauge_Boss", boss, SteelPolished, 0.64f, plateTop + 0.105f, -0.22f);

        // ---- slotted reference block ----
        var slotBlock = new MeshBuilder();
        slotBlock.AddBox(V(0, 0.045f, 0), V(0.28f, 0.09f, 0.16f), 0.008f);
        var slot = AddPart(s, "Gauge_SlotBlock", slotBlock, SteelMid, 0.05f, plateTop, -0.29f, rotY: -4f);
        var slotDark = new MeshBuilder();
        slotDark.AddBox(V(0, 0.0912f, 0), V(0.17f, 0.0038f, 0.05f));
        AddChild(s, slot, "Gauge_Slot", slotDark, Rubber);

        // ---- V-block ----
        var vblock = new MeshBuilder();
        vblock.AddBox(V(0, 0.02f, 0), V(0.30f, 0.04f, 0.24f), 0.006f);
        vblock.AddBox(V(-0.060f, 0.095f, 0), V(0.032f, 0.16f, 0.24f), 0.005f, MeshBuilder.Rigid(0, 0, 0, rollDeg: -45f));
        vblock.AddBox(V(0.060f, 0.095f, 0), V(0.032f, 0.16f, 0.24f), 0.005f, MeshBuilder.Rigid(0, 0, 0, rollDeg: 45f));
        AddPart(s, "Gauge_VBlock", vblock, SteelMid, -0.56f, plateTop, -0.35f);

        // ---- dial indicator on a stand, probe touching Gauge_StepA ----
        {
            float bx = -0.47f, bz = -0.36f;
            var dial = new MeshBuilder();
            dial.AddBox(V(0, 0.03f, 0), V(0.16f, 0.06f, 0.12f), 0.010f);
            dial.AddCylinder(V(0.045f, 0.23f, 0f), 0.014f, 0.34f, 14);
            dial.AddCylinder(V(0.045f, 0.36f, 0f), 0.028f, 0.055f, 16, 0.005f);
            dial.AddBar(V(0.045f, 0.37f, 0f), V(0f, 0.37f, 0.22f), 0.028f, 0.028f, 0.004f);
            // bezel (axis along Z) and back cap
            dial.AddTube(Vector3D<float>.Zero, 0.078f, 0.060f, 0.045f, 26, MeshBuilder.Rigid(0f, 0.27f, 0.22f, pitchDeg: 90f));
            dial.AddCylinder(Vector3D<float>.Zero, 0.077f, 0.012f, 24, 0.0f, MeshBuilder.Rigid(0f, 0.27f, 0.235f, pitchDeg: 90f));
            // stem + rubber boot down to the gauge block top (local y = 0.10)
            dial.AddCylinder(V(0f, 0.15f, 0.22f), 0.011f, 0.10f, 14);
            dial.AddCylinder(V(0f, 0.19f, 0.22f), 0.021f, 0.03f, 16, 0.006f);
            var dialRoot = AddPart(s, "Gauge_DialIndicator", dial, SteelLight, bx, plateTop, bz);

            var face = new MeshBuilder();
            face.AddCylinder(Vector3D<float>.Zero, 0.061f, 0.006f, 24, 0.0f, MeshBuilder.Rigid(0f, 0.27f, 0.1975f, pitchDeg: 90f));
            AddChild(s, dialRoot, "Gauge_DialFace", face, White);

            var hub = new MeshBuilder();
            hub.AddCylinder(Vector3D<float>.Zero, 0.011f, 0.014f, 14, 0.0f, MeshBuilder.Rigid(0f, 0.27f, 0.191f, pitchDeg: 90f));
            AddChild(s, dialRoot, "Gauge_DialHub", hub, Rubber);

            var needle = new MeshBuilder();
            needle.AddBox(V(0.036f, 0f, 0f), V(0.062f, 0.007f, 0.004f));
            AddChild(s, dialRoot, "Gauge_DialNeedle", needle, Red, 0f, 0.27f, 0.190f, rotZ: 35f);
        }

        if (options.IncludeDefects)
        {
            var bump = new MeshBuilder();
            bump.AddSphere(V(0, 0, 0), 0.032f, 16, 10);
            AddPart(s, "Gauge_Defect_Bump", bump, Red, -0.10f, plateTop + 0.20f + 0.012f, 0.08f);
        }
    }

    // =====================================================================
    // Surface Defect
    // =====================================================================
    private static void BuildSurfaceDefect(SceneService s, IndustrialSceneOptions options, Random rng)
    {
        BuildFloor(s, 6f, 5f, aisleLines: false);
        BuildBackWall(s, frontZ: 1.70f, width: 6f, height: 3.0f, windows: false, columnSpacing: 2.3f);

        // ---- heavy machine table ----
        const float tableTop = 0.30f;
        var baseMb = new MeshBuilder();
        baseMb.AddBox(V(0, 0.135f, 0), V(1.62f, 0.21f, 1.04f), 0.02f);
        baseMb.AddBox(V(0, tableTop - 0.03f, 0), V(1.84f, 0.06f, 1.22f), 0.018f);
        foreach (float fx in new[] { -0.80f, 0.80f })
            foreach (float fz in new[] { -0.49f, 0.49f })
                baseMb.AddCylinder(V(fx, 0.015f, fz), 0.06f, 0.03f, 16, 0.006f);
        AddPart(s, "Machine_Table", baseMb, SteelDark);

        // ---- brushed steel test plate ----
        const float plateH = 0.036f;
        const float plateTop = tableTop + plateH;
        var plateMb = new MeshBuilder();
        plateMb.AddBox(V(0, tableTop + plateH * 0.5f, 0), V(1.36f, plateH, 0.88f), 0.007f);
        var plate = AddPart(s, "Test_Plate", plateMb, PlateSteel);

        var holes = new MeshBuilder();
        foreach (float hx in new[] { -0.60f, 0.60f })
            foreach (float hz in new[] { -0.36f, 0.36f })
                holes.AddCylinder(V(hx, plateTop + 0.0008f, hz), 0.026f, 0.0036f, 18);
        AddChild(s, plate, "Test_Plate_Holes", holes, SteelDark);

        // ---- edge clamps ----
        for (int i = 0; i < 2; i++)
        {
            float cx = i == 0 ? -0.42f : 0.42f;
            float cz = i == 0 ? -0.52f : 0.52f;
            float yaw = i == 0 ? 0f : 180f;
            var clamp = new MeshBuilder();
            clamp.AddBox(V(0, 0.015f, 0), V(0.10f, 0.03f, 0.10f), 0.008f);
            clamp.AddBox(V(0, 0.075f, 0.015f), V(0.05f, 0.15f, 0.05f), 0.008f);
            clamp.AddBar(V(0, 0.135f, 0.02f), V(0, 0.10f, 0.155f), 0.042f, 0.032f, 0.006f);
            clamp.AddPrismY(V(0, 0.155f, 0.015f), 6, 0.024f, 0.02f, 15f);
            var clampVm = AddPart(s, $"Table_Clamp_{i}", clamp, Anodized, cx, tableTop, cz, rotY: yaw);
            var pad = new MeshBuilder();
            pad.AddCylinder(V(0, 0.058f, 0.138f), 0.028f, 0.04f, 16, 0.006f);
            AddChild(s, clampVm, $"Table_Clamp_{i}_Pad", pad, SteelLight);
        }

        // ---- surface defects ----
        float defectY = plateTop + 0.0016f;

        var scratch1 = new MeshBuilder();
        scratch1.AddBox(V(0, 0, 0), V(0.30f, 0.003f, 0.010f));
        scratch1.AddBox(V(0.16f, 0, 0.018f), V(0.16f, 0.003f, 0.008f), 0f, MeshBuilder.Rigid(0, 0, 0, yawDeg: 14f));
        AddPart(s, "Surface_Scratch_1", scratch1, ScratchDark, -0.25f, defectY, 0.13f, rotY: 25f);

        var scratch2 = new MeshBuilder();
        scratch2.AddBox(V(0, 0, 0), V(0.20f, 0.003f, 0.009f));
        scratch2.AddBox(V(0.07f, 0, 0.035f), V(0.11f, 0.003f, 0.007f), 0f, MeshBuilder.Rigid(0, 0, 0, yawDeg: -22f));
        AddPart(s, "Surface_Scratch_2", scratch2, ScratchDark, 0.20f, defectY, -0.18f, rotY: -40f);

        var pit = new MeshBuilder();
        pit.AddCylinder(V(0, 0, 0), 0.045f, 0.004f, 22, 0.001f);
        AddPart(s, "Surface_Pit_1", pit, ScratchDark, 0.32f, defectY, 0.20f);

        var stain = new MeshBuilder();
        stain.AddCylinder(V(0, 0, 0), 0.075f, 0.0018f, 22, 0f);
        stain.AddCylinder(V(0.070f, 0, 0.025f), 0.052f, 0.0018f, 20, 0f);
        stain.AddCylinder(V(-0.060f, 0, -0.030f), 0.058f, 0.0018f, 20, 0f);
        stain.AddCylinder(V(0.020f, 0, -0.060f), 0.048f, 0.0018f, 20, 0f);
        AddPart(s, "Surface_Stain_1", stain, StainBrown, -0.42f, defectY, -0.20f, rotY: 20f);

        if (options.IncludeDefects)
        {
            var extra = new MeshBuilder();
            extra.AddBox(V(0, 0, 0), V(0.24f, 0.004f, 0.011f));
            extra.AddBox(V(-0.075f, 0, 0.028f), V(0.13f, 0.004f, 0.008f), 0f, MeshBuilder.Rigid(0, 0, 0, yawDeg: 24f));
            float ex = 0.02f + (float)(rng.NextDouble() - 0.5) * 0.08f;
            AddPart(s, "Surface_Scratch_Defect", extra, ScratchDark, ex, defectY, -0.02f, rotY: 12f);
        }

        // ---- overhead vision light bar on a small gantry ----
        var gantry = new MeshBuilder();
        foreach (float gx in new[] { -0.86f, 0.86f })
        {
            gantry.AddBox(V(gx, 0.58f, 0.78f), V(0.07f, 1.16f, 0.07f), 0.012f);
            gantry.AddBox(V(gx, 0.02f, 0.78f), V(0.18f, 0.04f, 0.18f), 0.008f);
        }
        gantry.AddBox(V(0, 1.14f, 0.76f), V(1.84f, 0.075f, 0.075f), 0.014f);
        foreach (float gx in new[] { -0.40f, 0.40f })
            gantry.AddBox(V(gx, 1.105f, 0.46f), V(0.045f, 0.045f, 0.56f), 0.010f);
        AddPart(s, "Inspection_Gantry", gantry, Aluminum);

        var lightHousing = new MeshBuilder();
        lightHousing.AddBox(V(0, 1.075f, 0.20f), V(0.92f, 0.04f, 0.09f), 0.010f);
        AddPart(s, "Inspection_LightBar_Housing", lightHousing, SteelDark);

        var emitter = new MeshBuilder();
        emitter.AddBox(V(0, 1.043f, 0.185f), V(0.82f, 0.018f, 0.04f), 0.003f);
        AddPart(s, "Inspection_LightBar_Emitter", emitter, LampLit);

        var cable = new MeshBuilder();
        cable.AddTubePath(new[]
        {
            V(0.44f, 1.075f, 0.24f), V(0.54f, 1.07f, 0.30f), V(0.72f, 1.11f, 0.55f),
            V(0.83f, 1.13f, 0.74f), V(0.86f, 0.90f, 0.80f), V(0.86f, 0.08f, 0.80f)
        }, 0.016f, 8);
        AddPart(s, "Inspection_LightBar_Cable", cable, Rubber);
    }
}
