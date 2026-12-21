using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// CAD mesh file support: STL (binary + ASCII) and OBJ/MTL import and export.
/// STL and OBJ carry no unit metadata; CAD tools commonly write millimetres, so both
/// importers scale by 0.001 (mm → scene metres) and exporters multiply by 1000.
/// </summary>
public static class MeshFileService
{
    /// <summary>Scale applied to imported STL/OBJ coordinates (millimetres to metres).</summary>
    public const float ImportUnitScale = 0.001f;

    /// <summary>Scale applied to exported STL/OBJ coordinates (metres to millimetres).</summary>
    public const float ExportUnitScale = 1000f;

    private static readonly Vector4D<float> DefaultAlbedo = new(0.74f, 0.76f, 0.79f, 1f);

    // ======================= Import =======================

    public static List<SceneObjectViewModel> Import(string filePath, float unitScale = ImportUnitScale)
    {
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".stl" => new List<SceneObjectViewModel> { ImportStl(filePath, unitScale) },
            ".obj" => ImportObj(filePath, unitScale),
            _ => throw new NotSupportedException($"Unsupported model format: {ext}")
        };
    }

    public static SceneObjectViewModel ImportStl(string filePath, float unitScale = ImportUnitScale)
    {
        byte[] data = File.ReadAllBytes(filePath);
        MeshData mesh = IsBinaryStl(data)
            ? ParseBinaryStl(data, unitScale)
            : ParseAsciiStl(Encoding.UTF8.GetString(data), unitScale);
        if (mesh.Indices.Length < 3)
            throw new InvalidDataException("The STL file contains no triangles.");

        string name = Path.GetFileNameWithoutExtension(filePath);
        return CreateVm(name, mesh, DefaultAlbedo, metallic: 0.2f, roughness: 0.55f);
    }

    private static bool IsBinaryStl(byte[] data)
    {
        if (data.Length < 84) return false;
        uint count = BitConverter.ToUInt32(data, 80);
        long expected = 84L + 50L * count;
        if (expected == data.Length) return true;
        string head = Encoding.ASCII.GetString(data, 0, Math.Min(256, data.Length)).TrimStart();
        if (head.StartsWith("solid", StringComparison.OrdinalIgnoreCase) &&
            head.Contains("facet", StringComparison.OrdinalIgnoreCase))
            return false;
        return expected <= data.Length && count > 0;
    }

    private static MeshData ParseBinaryStl(byte[] data, float unitScale)
    {
        uint declared = BitConverter.ToUInt32(data, 80);
        long available = (data.Length - 84L) / 50L;
        int count = (int)Math.Min(declared, available);
        var builder = new MeshBuilder();
        for (int i = 0; i < count; i++)
        {
            int o = 84 + i * 50;
            var normal = new Vector3D<float>(
                BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            var a = new Vector3D<float>(
                BitConverter.ToSingle(data, o + 12), BitConverter.ToSingle(data, o + 16), BitConverter.ToSingle(data, o + 20)) * unitScale;
            var b = new Vector3D<float>(
                BitConverter.ToSingle(data, o + 24), BitConverter.ToSingle(data, o + 28), BitConverter.ToSingle(data, o + 32)) * unitScale;
            var c = new Vector3D<float>(
                BitConverter.ToSingle(data, o + 36), BitConverter.ToSingle(data, o + 40), BitConverter.ToSingle(data, o + 44)) * unitScale;
            AddStlTriangle(builder, a, b, c, normal);
        }
        return builder.Build();
    }

    private static MeshData ParseAsciiStl(string text, float unitScale)
    {
        var builder = new MeshBuilder();
        var facet = new List<Vector3D<float>>(3);
        var normal = Vector3D<float>.Zero;
        using var reader = new StringReader(text);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            line = line.Trim();
            if (line.StartsWith("facet normal", StringComparison.OrdinalIgnoreCase))
            {
                var parts = SplitTokens(line);
                normal = parts.Length >= 5 && TryFloat(parts[2], out float nx) && TryFloat(parts[3], out float ny) && TryFloat(parts[4], out float nz)
                    ? new Vector3D<float>(nx, ny, nz)
                    : Vector3D<float>.Zero;
                facet.Clear();
            }
            else if (line.StartsWith("vertex", StringComparison.OrdinalIgnoreCase))
            {
                var parts = SplitTokens(line);
                if (parts.Length >= 4 && TryFloat(parts[1], out float x) && TryFloat(parts[2], out float y) && TryFloat(parts[3], out float z))
                    facet.Add(new Vector3D<float>(x, y, z) * unitScale);
                if (facet.Count == 3)
                {
                    AddStlTriangle(builder, facet[0], facet[1], facet[2], normal);
                    facet.Clear();
                }
            }
        }
        return builder.Build();
    }

    private static void AddStlTriangle(MeshBuilder builder, Vector3D<float> a, Vector3D<float> b, Vector3D<float> c, Vector3D<float> normal)
    {
        float n2 = normal.X * normal.X + normal.Y * normal.Y + normal.Z * normal.Z;
        if (n2 < 1e-12f)
        {
            var e1 = b - a;
            var e2 = c - a;
            normal = Vector3D.Cross(e1, e2);
            n2 = normal.X * normal.X + normal.Y * normal.Y + normal.Z * normal.Z;
        }
        if (n2 < 1e-16f)
            return;
        builder.AddTriangle(a, b, c, normal);
    }

    private sealed class ObjCorner
    {
        public int V;
        public int Vt = -1;
        public int Vn = -1;
    }

    private sealed class ObjGroup
    {
        public string Name = "";
        public string? Material;
        public readonly List<(ObjCorner A, ObjCorner B, ObjCorner C)> Triangles = new();
    }

    private static List<SceneObjectViewModel> ImportObj(string filePath, float unitScale)
    {
        string directory = Path.GetDirectoryName(filePath) ?? ".";
        string baseName = Path.GetFileNameWithoutExtension(filePath);
        var positions = new List<Vector3D<float>>();
        var texCoords = new List<Vector2D<float>>();
        var normals = new List<Vector3D<float>>();
        var materials = new Dictionary<string, Vector4D<float>>(StringComparer.OrdinalIgnoreCase);
        var groups = new List<ObjGroup>();
        var groupMap = new Dictionary<(string Name, string Mat), ObjGroup>();
        string objectName = baseName;
        string? currentMaterial = null;

        ObjGroup GetGroup()
        {
            var key = (objectName, currentMaterial ?? "");
            if (!groupMap.TryGetValue(key, out var group))
            {
                group = new ObjGroup { Name = objectName, Material = currentMaterial };
                groupMap[key] = group;
                groups.Add(group);
            }
            return group;
        }

        foreach (var rawLine in File.ReadLines(filePath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = SplitTokens(line);
            if (parts.Length == 0) continue;
            switch (parts[0])
            {
                case "v":
                    if (parts.Length >= 4 && TryFloat(parts[1], out float vx) && TryFloat(parts[2], out float vy) && TryFloat(parts[3], out float vz))
                        positions.Add(new Vector3D<float>(vx, vy, vz));
                    break;
                case "vt":
                    if (parts.Length >= 3 && TryFloat(parts[1], out float u) && TryFloat(parts[2], out float vv))
                        texCoords.Add(new Vector2D<float>(u, vv));
                    break;
                case "vn":
                    if (parts.Length >= 4 && TryFloat(parts[1], out float nx) && TryFloat(parts[2], out float ny) && TryFloat(parts[3], out float nz))
                        normals.Add(new Vector3D<float>(nx, ny, nz));
                    break;
                case "o":
                case "g":
                    if (parts.Length > 1)
                    {
                        string candidate = line.Substring(parts[0].Length).Trim();
                        if (candidate.Length > 0)
                            objectName = candidate;
                    }
                    break;
                case "usemtl":
                    currentMaterial = parts.Length > 1 ? line.Substring(parts[0].Length).Trim() : null;
                    break;
                case "mtllib":
                    string mtlName = line.Substring(parts[0].Length).Trim();
                    if (mtlName.Length > 0)
                        LoadMtl(Path.Combine(directory, mtlName), materials);
                    break;
                case "f":
                    if (parts.Length < 4) break;
                    var corners = new List<ObjCorner>(parts.Length - 1);
                    bool valid = true;
                    for (int i = 1; i < parts.Length; i++)
                    {
                        if (!TryParseCorner(parts[i], positions.Count, texCoords.Count, normals.Count, out var corner))
                        {
                            valid = false;
                            break;
                        }
                        corners.Add(corner);
                    }
                    if (!valid) continue;
                    var target = GetGroup();
                    for (int i = 1; i + 1 < corners.Count; i++)
                        target.Triangles.Add((corners[0], corners[i], corners[i + 1]));
                    break;
            }
        }

        var result = new List<SceneObjectViewModel>();
        var nameCounts = groups.Where(g => g.Triangles.Count > 0)
            .GroupBy(g => g.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            if (group.Triangles.Count == 0) continue;
            var mesh = BuildObjMesh(group, positions, texCoords, normals, unitScale);
            if (mesh.Indices.Length == 0) continue;

            string name = group.Name;
            if (nameCounts.TryGetValue(group.Name, out int count) && count > 1 && !string.IsNullOrEmpty(group.Material))
                name = $"{group.Name}_{group.Material}";

            Vector4D<float> albedo = group.Material != null && materials.TryGetValue(group.Material, out var kd)
                ? kd
                : DefaultAlbedo;
            result.Add(CreateVm(name, mesh, albedo, metallic: 0.05f, roughness: 0.6f));
        }

        if (result.Count == 0)
            throw new InvalidDataException("The OBJ file contains no faces.");
        return result;
    }

    private static MeshData BuildObjMesh(ObjGroup group, List<Vector3D<float>> positions, List<Vector2D<float>> texCoords,
        List<Vector3D<float>> normals, float unitScale)
    {
        // Smooth (area-weighted) normals for faces that do not reference vn.
        var smooth = new Vector3D<float>[positions.Count];
        foreach (var (a, b, c) in group.Triangles)
        {
            if (a.Vn >= 0 && b.Vn >= 0 && c.Vn >= 0)
                continue;
            var pa = positions[a.V];
            var pb = positions[b.V];
            var pc = positions[c.V];
            var faceNormal = Vector3D.Cross(pb - pa, pc - pa);
            smooth[a.V] += faceNormal;
            smooth[b.V] += faceNormal;
            smooth[c.V] += faceNormal;
        }

        var vertices = new List<Vertex>();
        var indices = new List<uint>();
        var lookup = new Dictionary<(int V, int Vt, int Vn), uint>();

        uint GetVertex(ObjCorner corner)
        {
            var key = (corner.V, corner.Vt, corner.Vn);
            if (lookup.TryGetValue(key, out uint existing))
                return existing;

            Vector3D<float> normal;
            float nx, ny, nz;
            if (corner.Vn >= 0 && corner.Vn < normals.Count)
            {
                normal = normals[corner.Vn];
                nx = normal.X; ny = normal.Y; nz = normal.Z;
            }
            else
            {
                normal = smooth[corner.V];
                nx = normal.X; ny = normal.Y; nz = normal.Z;
            }
            float len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            normal = len > 1e-8f ? new Vector3D<float>(nx / len, ny / len, nz / len) : Vector3D<float>.UnitY;

            Vector2D<float> uv = corner.Vt >= 0 && corner.Vt < texCoords.Count ? texCoords[corner.Vt] : Vector2D<float>.Zero;
            uint index = (uint)vertices.Count;
            vertices.Add(new Vertex(positions[corner.V] * unitScale, normal, texCoord: uv));
            lookup[key] = index;
            return index;
        }

        foreach (var (a, b, c) in group.Triangles)
        {
            uint ia = GetVertex(a), ib = GetVertex(b), ic = GetVertex(c);
            if (ia == ib || ib == ic || ia == ic) continue;
            indices.Add(ia);
            indices.Add(ib);
            indices.Add(ic);
        }

        var array = vertices.ToArray();
        MeshFactory.EnsureTangents(array);
        return new MeshData(array, indices.ToArray());
    }

    private static void LoadMtl(string mtlPath, Dictionary<string, Vector4D<float>> materials)
    {
        if (!File.Exists(mtlPath)) return;
        string? current = null;
        foreach (var rawLine in File.ReadLines(mtlPath))
        {
            string line = rawLine.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = SplitTokens(line);
            if (parts.Length == 0) continue;
            if (parts[0] == "newmtl" && parts.Length > 1)
            {
                current = line.Substring(parts[0].Length).Trim();
            }
            else if (parts[0] == "Kd" && current != null && parts.Length >= 4 &&
                     TryFloat(parts[1], out float r) && TryFloat(parts[2], out float g) && TryFloat(parts[3], out float b))
            {
                materials[current] = new Vector4D<float>(r, g, b, 1f);
            }
        }
    }

    private static bool TryParseCorner(string token, int positionCount, int texCoordCount, int normalCount, out ObjCorner corner)
    {
        corner = new ObjCorner();
        var parts = token.Split('/');
        if (parts.Length == 0 || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int v))
            return false;
        if (!TryResolveIndex(v, positionCount, out corner.V)) return false;

        if (parts.Length > 1 && parts[1].Length > 0)
        {
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int vt)) return false;
            if (!TryResolveIndex(vt, texCoordCount, out corner.Vt)) return false;
        }
        if (parts.Length > 2 && parts[2].Length > 0)
        {
            if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int vn)) return false;
            if (!TryResolveIndex(vn, normalCount, out corner.Vn)) return false;
        }
        return true;
    }

    private static bool TryResolveIndex(int raw, int count, out int index)
    {
        index = raw > 0 ? raw - 1 : raw < 0 ? count + raw : -1;
        return index >= 0 && index < count;
    }

    private static SceneObjectViewModel CreateVm(string name, MeshData mesh, Vector4D<float> albedo, float metallic, float roughness)
    {
        var obj = new SceneObject
        {
            Name = name,
            MeshBlueprint = mesh,
            Material = new Material
            {
                Name = name + " Material",
                Albedo = albedo,
                Metallic = metallic,
                Roughness = roughness
            }
        };
        return new SceneObjectViewModel(obj);
    }

    // ======================= Export =======================

    public static void ExportStl(string filePath, IReadOnlyList<SceneObjectViewModel> roots)
    {
        var triangles = CollectWorldTriangles(roots);
        if (triangles.Count == 0)
            throw new InvalidDataException("The scene contains no meshes to export.");

        using var stream = File.Create(filePath);
        using var writer = new BinaryWriter(stream, Encoding.ASCII, leaveOpen: false);
        var header = new byte[80];
        byte[] tag = Encoding.ASCII.GetBytes("VirtualPathCore binary STL (mm)");
        Array.Copy(tag, header, Math.Min(tag.Length, header.Length));
        writer.Write(header);
        writer.Write((uint)triangles.Count);
        foreach (var tri in triangles)
        {
            WriteVector(writer, tri.Normal);
            WriteVector(writer, tri.A);
            WriteVector(writer, tri.B);
            WriteVector(writer, tri.C);
            writer.Write((ushort)0);
        }
    }

    public static void ExportObj(string filePath, IReadOnlyList<SceneObjectViewModel> roots)
    {
        var objects = CollectMeshObjects(roots);
        if (objects.Count == 0)
            throw new InvalidDataException("The scene contains no meshes to export.");

        string directory = Path.GetDirectoryName(filePath) ?? ".";
        string mtlFileName = Path.GetFileNameWithoutExtension(filePath) + ".mtl";
        var sb = new StringBuilder();
        var mtl = new StringBuilder();
        sb.AppendLine("# VirtualPathCore OBJ export (units: millimetres)");
        sb.AppendLine("mtllib " + mtlFileName);

        int vertexBase = 1;
        int materialIndex = 0;
        foreach (var (obj, world) in objects)
        {
            var mesh = obj.MeshBlueprint!;
            materialIndex++;
            string objectName = SanitizeToken(obj.Name, $"Object_{materialIndex}");
            string materialName = SanitizeToken(obj.Name, "Object") + "_mat" + materialIndex;
            var material = obj.Material;
            var albedo = material?.Albedo ?? DefaultAlbedo;

            mtl.AppendLine("newmtl " + materialName);
            mtl.AppendLine($"Kd {F(albedo.X)} {F(albedo.Y)} {F(albedo.Z)}");
            mtl.AppendLine($"Ks 0.1 0.1 0.1");
            mtl.AppendLine($"Ns {F(Math.Clamp(1f - (material?.Roughness ?? 0.6f), 0.01f, 1f) * 64f)}");
            mtl.AppendLine("d 1");
            mtl.AppendLine("illum 2");
            mtl.AppendLine();

            sb.AppendLine("o " + objectName);
            sb.AppendLine("usemtl " + materialName);

            var normalMatrix = Matrix4X4.Transpose(world.Invert());
            foreach (var vertex in mesh.Vertices)
            {
                var p = Vector3D.Transform(vertex.Position, world) * ExportUnitScale;
                var n = Normalize(TransformDirection(vertex.Normal, normalMatrix));
                sb.AppendLine($"v {F(p.X)} {F(p.Y)} {F(p.Z)}");
                sb.AppendLine($"vt {F(vertex.TexCoord.X)} {F(vertex.TexCoord.Y)}");
                sb.AppendLine($"vn {F(n.X)} {F(n.Y)} {F(n.Z)}");
            }

            var indices = mesh.Indices;
            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int a = vertexBase + (int)indices[i];
                int b = vertexBase + (int)indices[i + 1];
                int c = vertexBase + (int)indices[i + 2];
                sb.AppendLine($"f {a}/{a}/{a} {b}/{b}/{b} {c}/{c}/{c}");
            }
            sb.AppendLine();
            vertexBase += mesh.Vertices.Length;
        }

        var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        File.WriteAllText(filePath, sb.ToString(), utf8);
        File.WriteAllText(Path.Combine(directory, mtlFileName), mtl.ToString(), utf8);
    }

    private readonly record struct WorldTriangle(Vector3D<float> A, Vector3D<float> B, Vector3D<float> C, Vector3D<float> Normal);

    private static List<WorldTriangle> CollectWorldTriangles(IReadOnlyList<SceneObjectViewModel> roots)
    {
        var result = new List<WorldTriangle>();
        foreach (var (obj, world) in CollectMeshObjects(roots))
        {
            var mesh = obj.MeshBlueprint!;
            var v = mesh.Vertices;
            var idx = mesh.Indices;
            for (int i = 0; i + 2 < idx.Length; i += 3)
            {
                var a = Vector3D.Transform(v[idx[i]].Position, world) * ExportUnitScale;
                var b = Vector3D.Transform(v[idx[i + 1]].Position, world) * ExportUnitScale;
                var c = Vector3D.Transform(v[idx[i + 2]].Position, world) * ExportUnitScale;
                var n = Vector3D.Cross(b - a, c - a);
                float len = MathF.Sqrt(n.X * n.X + n.Y * n.Y + n.Z * n.Z);
                if (len < 1e-9f) continue;
                n = n * (1f / len);
                result.Add(new WorldTriangle(a, b, c, n));
            }
        }
        return result;
    }

    private static List<(SceneObject Obj, Matrix4X4<float> World)> CollectMeshObjects(IReadOnlyList<SceneObjectViewModel> roots)
    {
        var result = new List<(SceneObject, Matrix4X4<float>)>();
        if (roots == null) return result;
        void Walk(SceneObjectViewModel vm)
        {
            var obj = vm.SceneObject;
            if (obj.Active && obj.MeshBlueprint != null && obj.MeshBlueprint.Vertices.Length > 0 &&
                obj.MeshBlueprint.Indices.Length >= 3)
            {
                result.Add((obj, obj.Transform.WorldMatrix));
            }
            foreach (var child in vm.Children)
                Walk(child);
        }
        foreach (var root in roots)
            Walk(root);
        return result;
    }

    private static Vector3D<float> TransformDirection(Vector3D<float> n, Matrix4X4<float> m)
        => new(n.X * m.M11 + n.Y * m.M21 + n.Z * m.M31,
               n.X * m.M12 + n.Y * m.M22 + n.Z * m.M32,
               n.X * m.M13 + n.Y * m.M23 + n.Z * m.M33);

    private static Vector3D<float> Normalize(Vector3D<float> v)
    {
        float len = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
        return len > 1e-8f ? v * (1f / len) : Vector3D<float>.UnitY;
    }

    private static void WriteVector(BinaryWriter writer, Vector3D<float> v)
    {
        writer.Write(v.X);
        writer.Write(v.Y);
        writer.Write(v.Z);
    }

    private static string SanitizeToken(string name, string fallback)
    {
        if (string.IsNullOrWhiteSpace(name)) return fallback;
        var sb = new StringBuilder(name.Length);
        foreach (char ch in name)
            sb.Append(char.IsWhiteSpace(ch) ? '_' : ch);
        return sb.Length == 0 ? fallback : sb.ToString();
    }

    private static string F(float value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string[] SplitTokens(string line)
        => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static bool TryFloat(string token, out float value)
        => float.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
}
