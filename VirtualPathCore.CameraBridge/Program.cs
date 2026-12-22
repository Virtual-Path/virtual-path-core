using VirtualPathCore.Services;

namespace VirtualPathCore.CameraBridge;

/// <summary>
/// Entry point for the headless virtual camera. Renders the scene without any UI window
/// through a GLFW offscreen context and either serves it over HTTP (<c>--serve</c>) or
/// exports Vision datasets (<c>--export-vision</c>).
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Contains("--export-vision"))
            return DatasetExportProgram.Run(args);

        if (args.Contains("--serve"))
            return RunServe(args);

        PrintUsage();
        return args.Contains("--help") || args.Contains("-h") ? 0 : 1;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("VirtualPathCore.CameraBridge - headless virtual camera");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  --serve [--port 8080] [--fps 30] [--width 1280] [--height 720]");
        Console.WriteLine("          [--scene <name>] [--seed <n>] [--workpieces <n>] [--no-defects]");
        Console.WriteLine("  --export-vision <dir> [--out <dir>] [--scene <name>] [--variants <n>]");
        Console.WriteLine("          [--seed <n>] [--workpieces <n>] [--no-defects] [--width <n>] [--height <n>]");
        Console.WriteLine();
        Console.WriteLine("Scenes: inspection-line, bin-picking, palletizing, assembly, measurement, surface-defect");
        Console.WriteLine("        (every procedural scene ships with a looping preset animation).");
        Console.WriteLine("See docs/camerabridge-api.md for HTTP endpoints and dataset formats.");
    }

    /// <summary>解析 --port / --fps / --width / --height 等参数（带默认值）。</summary>
    private static int RunServe(string[] args)
    {
        int port = ArgInt(args, "--port", 8080);
        int fps = ArgInt(args, "--fps", 30);
        int w = ArgInt(args, "--width", 1280);
        int h = ArgInt(args, "--height", 720);
        string? sceneName = ArgString(args, "--scene", null);
        IndustrialSceneOptions? sceneOptions = null;
        if (!string.IsNullOrWhiteSpace(sceneName))
        {
            sceneOptions = new IndustrialSceneOptions
            {
                SceneType = ParseSceneType(sceneName!),
                Seed = ArgInt(args, "--seed", 42),
                WorkpieceCount = ArgInt(args, "--workpieces", 8),
                IncludeDefects = !args.Contains("--no-defects", StringComparer.OrdinalIgnoreCase)
            };
        }

        return ServeProgram.Run(w, h, port, fps, sceneOptions);
    }

    private static int ArgInt(string[] args, string name, int fallback)
    {
        int i = Array.IndexOf(args, name);
        if (i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out int v))
            return v;
        return fallback;
    }

    private static string? ArgString(string[] args, string name, string? fallback)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : fallback;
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
