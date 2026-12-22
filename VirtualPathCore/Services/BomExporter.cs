using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using VirtualPathCore.Models;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Exports a bill of materials (CSV) for the scene: one row per mesh-bearing object with world
/// dimensions in millimetres, world position, material properties and parametric parameters.
/// </summary>
public static class BomExporter
{
    public const string Header = "Name,Kind,Length_mm,Height_mm,Depth_mm,PosX_mm,PosY_mm,PosZ_mm,Material,Metallic,Roughness,Parameters";

    public static List<string> BuildRows(IEnumerable<SceneObjectViewModel> roots)
    {
        var rows = new List<string>();
        if (roots == null) return rows;
        void Walk(SceneObjectViewModel vm, string path)
        {
            var obj = vm.SceneObject;
            string fullName = string.IsNullOrEmpty(path) ? vm.Name : $"{path}/{vm.Name}";
            var mesh = obj.MeshBlueprint;
            if (obj.Active && mesh != null && mesh.Vertices.Length > 0)
            {
                var world = obj.Transform.WorldMatrix;
                var min = new Silk.NET.Maths.Vector3D<float>(float.MaxValue);
                var max = new Silk.NET.Maths.Vector3D<float>(float.MinValue);
                foreach (var vertex in mesh.Vertices)
                {
                    var p = Silk.NET.Maths.Vector3D.Transform(vertex.Position, world);
                    min = Silk.NET.Maths.Vector3D.Min(min, p);
                    max = Silk.NET.Maths.Vector3D.Max(max, p);
                }
                var size = max - min;
                var material = obj.Material;
                var parametric = obj.GetCustomProperty<ParametricPrimitive>("Parametric");
                string kind = parametric != null ? "Parametric " + parametric.Kind : "Mesh";
                string parameters = parametric != null ? DescribeParameters(parametric) : "";
                var fields = new[]
                {
                    fullName,
                    kind,
                    Mm(size.X),
                    Mm(size.Y),
                    Mm(size.Z),
                    Mm(world.M41),
                    Mm(world.M42),
                    Mm(world.M43),
                    material?.Name ?? "",
                    (material?.Metallic ?? 0f).ToString("0.###", CultureInfo.InvariantCulture),
                    (material?.Roughness ?? 1f).ToString("0.###", CultureInfo.InvariantCulture),
                    parameters
                };
                rows.Add(string.Join(",", Array.ConvertAll(fields, Escape)));
            }
            foreach (var child in vm.Children)
                Walk(child, fullName);
        }
        foreach (var root in roots)
            Walk(root, "");
        return rows;
    }

    public static string ToCsv(IEnumerable<SceneObjectViewModel> roots)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        foreach (var row in BuildRows(roots))
            sb.AppendLine(row);
        return sb.ToString();
    }

    public static void ExportCsv(string path, IEnumerable<SceneObjectViewModel> roots)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        // UTF-8 with BOM so Excel detects the encoding.
        File.WriteAllText(path, ToCsv(roots), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Mm(float metres) => (metres * 1000f).ToString("0.##", CultureInfo.InvariantCulture);

    private static string DescribeParameters(ParametricPrimitive p)
    {
        return p.Kind switch
        {
            ParametricKind.Cylinder => $"Radius={Mm(p.Radius)};Height={Mm(p.Height)};Bevel={Mm(p.Bevel)};Sides={p.Sides}",
            ParametricKind.Tube => $"OuterRadius={Mm(p.Radius)};InnerRadius={Mm(p.InnerRadius)};Height={Mm(p.Height)};Sides={p.Sides}",
            ParametricKind.Prism => $"Sides={p.Sides};Circumradius={Mm(p.Radius)};Height={Mm(p.Height)}",
            _ => $"Length={Mm(p.SizeX)};Height={Mm(p.SizeY)};Depth={Mm(p.SizeZ)};Bevel={Mm(p.Bevel)}"
        };
    }

    private static string Escape(string? value)
    {
        value ??= "";
        if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0)
            return value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
