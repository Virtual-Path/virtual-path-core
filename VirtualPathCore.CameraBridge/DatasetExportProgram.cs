using System;
using System.IO;
using System.Linq;
using System.Threading;
using VirtualPathCore.Services;
using CoreDepthSnapshot = VirtualPathCore.Services.DepthSnapshot;

namespace VirtualPathCore.CameraBridge;

/// <summary>
/// Offline batch exporter: renders procedural industrial scenes headlessly and writes
/// Vision packages (depth.png, rgb.png, intrinsics.json, instances.json, manifest.json, pointcloud.ply).
/// Usage: VirtualPathCore.CameraBridge --export-vision <dir> [--scene bin-picking] [--variants 3] [--seed 42] [--workpieces 8] [--no-defects] [--width 640] [--height 480]
/// </summary>
internal static class DatasetExportProgram
{
    public static int Run(string[] args)
    {
        string? outDir = ArgString(args, "--export-vision", null) ?? ArgString(args, "--out", null);
        if (string.IsNullOrWhiteSpace(outDir))
        {
            Console.Error.WriteLine("--export-vision requires an output directory");
            return 2;
        }
        int width = Math.Clamp(ArgInt(args, "--width", 640), 64, 4096);
        int height = Math.Clamp(ArgInt(args, "--height", 480), 64, 4096);
        int variants = Math.Max(1, ArgInt(args, "--variants", 1));
        int baseSeed = ArgInt(args, "--seed", 42);
        int workpieces = ArgInt(args, "--workpieces", 8);
        bool defects = !args.Contains("--no-defects", StringComparer.OrdinalIgnoreCase);
        var sceneType = ParseSceneType(ArgString(args, "--scene", "inspection-line") ?? "inspection-line");
        Directory.CreateDirectory(outDir);

        using var host = new HeadlessGraphicsHost(width, height);
        using var target = new OffscreenTarget(host, width, height);
        var sceneService = new SceneService();
        var drawing = new SimpleDrawingService();
        host.OnRender += _ =>
        {
            target.Bind();
            drawing.Render(1.0 / 30.0);
        };
        host.OnUpdate += _ => drawing.Update(1.0 / 30.0);
        drawing.Load(new object[] { host, sceneService });

        Console.WriteLine($"=== vision dataset export: {sceneType} x{variants} -> {outDir} ({width}x{height}) ===");
        for (int i = 0; i < variants; i++)
        {
            int seed = baseSeed + i;
            var options = new IndustrialSceneOptions
            {
                SceneType = sceneType,
                Seed = seed,
                WorkpieceCount = workpieces,
                IncludeDefects = defects
            };
            IndustrialSceneGenerator.Build(sceneService, options);
            var preset = IndustrialSceneGenerator.GetCameraPreset(sceneType);
            drawing.SetCameraPose(preset.Target, preset.Distance, preset.PitchDegrees, preset.YawDegrees);
            drawing.SetCameraFov(preset.FovDegrees);
            host.RenderFrameAlways(1.0 / 30.0);
            host.RenderFrameAlways(1.0 / 30.0);

            float[] depth = target.ReadDepthNormalized();
            byte[] rgba = target.ReadPixelsRgba();
            string json = CoreDepthSnapshot.BuildIntrinsicsJson(width, height, drawing.CameraFovDegrees,
                drawing.CameraPosition, drawing.CameraFront, drawing.CameraRight, drawing.CameraUp,
                drawing.CameraNear, drawing.CameraFar);
            var capture = new CameraCapture(width, height, depth, drawing.CameraNear, drawing.CameraFar, json, rgba);
            var snapshots = sceneService.SceneObjects.Select(VisionDatasetExporter.Snapshot).ToList();
            string caseDir = Path.Combine(outDir, $"{sceneType}_{seed:0000}");
            var files = VisionDatasetExporter.ExportPackage(caseDir, capture, snapshots, sceneType.ToString(), seed, workpieces, defects);
            Console.WriteLine($"  [{i + 1}/{variants}] {caseDir}  objects={snapshots.Count}  files={files.Count}");
        }
        drawing.Unload();
        return 0;
    }

    private static string? ArgString(string[] args, string name, string? fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
    }

    private static int ArgInt(string[] args, string name, int fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int v) ? v : fallback;
    }

    private static IndustrialSceneType ParseSceneType(string name)
    {
        string key = name.Trim().ToLowerInvariant().Replace("_", "-");
        if (key.Contains("bin") || key.Contains("pick")) return IndustrialSceneType.BinPicking;
        if (key.Contains("pallet") || key.Contains("stack")) return IndustrialSceneType.Palletizing;
        if (key.Contains("assembl")) return IndustrialSceneType.Assembly;
        if (key.Contains("measure") || key.Contains("gauge")) return IndustrialSceneType.Measurement;
        if (key.Contains("surface") || key.Contains("defect")) return IndustrialSceneType.SurfaceDefect;
        return IndustrialSceneType.InspectionLine;
    }
}
