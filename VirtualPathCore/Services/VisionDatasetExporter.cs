using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

public sealed record SceneObjectSnapshot(
    string Name,
    string Class,
    float[] Position,
    float[] RotationDegrees,
    float[] Scale,
    float[] Albedo);

/// <summary>Exports a depth/RGB/intrinsics/ground-truth package that VirtualPathVision can load directly.</summary>
public static class VisionDatasetExporter
{
    public static SceneObjectSnapshot Snapshot(SceneObjectViewModel vm)
    {
        string name = vm.Name ?? string.Empty;
        string cls = "object";
        if (name.StartsWith("WP_Defect", StringComparison.OrdinalIgnoreCase) || name.Contains("Defect", StringComparison.OrdinalIgnoreCase))
            cls = "defect";
        else if (name.StartsWith("WP_", StringComparison.OrdinalIgnoreCase)) cls = "workpiece";
        else if (name.StartsWith("Part_", StringComparison.OrdinalIgnoreCase)) cls = "part";
        else if (name.StartsWith("Carton_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Pallet_", StringComparison.OrdinalIgnoreCase)) cls = "carton";
        else if (name.StartsWith("Assembly_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Fixture_", StringComparison.OrdinalIgnoreCase)) cls = "assembly";
        else if (name.StartsWith("Gauge_", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Granite_", StringComparison.OrdinalIgnoreCase)) cls = "gauge";
        else if (name.StartsWith("Surface_", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Surface_Scratch", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Surface_Pit", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("Surface_Stain", StringComparison.OrdinalIgnoreCase)) cls = "object";
        else if (name.StartsWith("Surface_", StringComparison.OrdinalIgnoreCase)) cls = "surface_defect";
        else if (name.StartsWith("Bin_", StringComparison.OrdinalIgnoreCase)) cls = "bin";
        var mat = vm.SceneObject.Material;
        float[] albedo = mat != null ? new[] { mat.Albedo.X, mat.Albedo.Y, mat.Albedo.Z } : new[] { 0.5f, 0.5f, 0.5f };
        return new SceneObjectSnapshot(name, cls,
            new[] { vm.PositionX, vm.PositionY, vm.PositionZ },
            new[] { vm.RotationX, vm.RotationY, vm.RotationZ },
            new[] { vm.ScaleX, vm.ScaleY, vm.ScaleZ },
            albedo);
    }

    public static IReadOnlyList<string> ExportPackage(string directory, CameraCapture capture,
        IReadOnlyList<SceneObjectSnapshot> objects, string sceneType, int seed, int workpieceCount, bool includeDefects)
    {
        if (directory == null) throw new ArgumentNullException(nameof(directory));
        if (capture == null) throw new ArgumentNullException(nameof(capture));
        Directory.CreateDirectory(directory);
        var files = new List<string>();

        string depthPath = Path.Combine(directory, "depth.png");
        var mm = DepthSnapshot.ToMillimetres(capture.NormalizedDepth, capture.Width, capture.Height, capture.Near, capture.Far);
        File.WriteAllBytes(depthPath, Png16Writer.EncodeGray16(mm, capture.Width, capture.Height));
        files.Add(depthPath);

        string? rgbPath = null;
        if (capture.Rgba != null)
        {
            rgbPath = Path.Combine(directory, "rgb.png");
            File.WriteAllBytes(rgbPath, Png16Writer.EncodeRgb(capture.Rgba, capture.Width, capture.Height));
            files.Add(rgbPath);
        }

        string intrinsicsPath = Path.Combine(directory, "intrinsics.json");
        File.WriteAllText(intrinsicsPath, capture.IntrinsicsJson, new UTF8Encoding(false));
        files.Add(intrinsicsPath);

        string plyPath = Path.Combine(directory, "pointcloud.ply");
        int pointCount = WriteColoredPly(plyPath, mm, capture);
        files.Add(plyPath);

        string manifestPath = Path.Combine(directory, "manifest.json");
        var manifest = new
        {
            sceneType,
            seed,
            workpieceCount,
            includeDefects,
            width = capture.Width,
            height = capture.Height,
            near = capture.Near,
            far = capture.Far,
            depthUnit = "mm",
            depthScale = 1.0,
            files = new
            {
                depth = "depth.png",
                rgb = rgbPath != null ? "rgb.png" : null,
                intrinsics = "intrinsics.json",
                pointCloud = "pointcloud.ply",
                instances = "instances.json"
            },
            pointCount,
            instances = objects
        };
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        files.Add(manifestPath);

        string instancesPath = Path.Combine(directory, "instances.json");
        var instancesDoc = new { sceneType, seed, objects };
        File.WriteAllText(instancesPath, JsonSerializer.Serialize(instancesDoc, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        files.Add(instancesPath);
        return files;
    }

    private static int WriteColoredPly(string path, ushort[] millimeters, CameraCapture capture)
    {
        double fx = 1.0, fy = 1.0, cx = capture.Width * 0.5, cy = capture.Height * 0.5;
        try
        {
            using var doc = JsonDocument.Parse(capture.IntrinsicsJson);
            var r = doc.RootElement;
            if (r.TryGetProperty("fx", out var fxEl)) fx = fxEl.GetDouble();
            if (r.TryGetProperty("fy", out var fyEl)) fy = fyEl.GetDouble();
            if (r.TryGetProperty("cx", out var cxEl)) cx = cxEl.GetDouble();
            if (r.TryGetProperty("cy", out var cyEl)) cy = cyEl.GetDouble();
        }
        catch
        {
            // fall back to centred pinhole
        }
        int w = capture.Width, h = capture.Height;
        var pts = new List<(float X, float Y, float Z, byte R, byte G, byte B)>();
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int idx = y * w + x;
                ushort zMm = millimeters[idx];
                if (zMm == 0) continue;
                double z = zMm;
                float px = (float)((x - cx) * z / fx);
                float py = (float)((y - cy) * z / fy);
                byte r = 200, g = 200, b = 200;
                if (capture.Rgba != null)
                {
                    int ci = idx * 4;
                    r = capture.Rgba[ci];
                    g = capture.Rgba[ci + 1];
                    b = capture.Rgba[ci + 2];
                }
                pts.Add((px, py, (float)z, r, g, b));
            }
        }
        var inv = CultureInfo.InvariantCulture;
        string header =
            "ply\n" +
            "format binary_little_endian 1.0\n" +
            "comment generated by Virtual Path Core VisionDatasetExporter\n" +
            $"element vertex {pts.Count}\n" +
            "property float x\n" +
            "property float y\n" +
            "property float z\n" +
            "property uchar red\n" +
            "property uchar green\n" +
            "property uchar blue\n" +
            "end_header\n";
        using var fs = File.Create(path);
        var headerBytes = Encoding.ASCII.GetBytes(header);
        fs.Write(headerBytes, 0, headerBytes.Length);
        using var bw = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: true);
        foreach (var p in pts)
        {
            bw.Write(p.X); bw.Write(p.Y); bw.Write(p.Z);
            bw.Write(p.R); bw.Write(p.G); bw.Write(p.B);
        }
        return pts.Count;
    }
}
