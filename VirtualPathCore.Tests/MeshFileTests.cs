using System;
using System.IO;
using System.Linq;
using System.Text;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class MeshFileTests
{
    private static string TempFile(string extension) => Path.Combine(Path.GetTempPath(), $"vp-mesh-{Guid.NewGuid():N}{extension}");

    private static (Vector3D<float> Min, Vector3D<float> Max) MeshBounds(MeshData mesh)
    {
        var min = new Vector3D<float>(float.MaxValue);
        var max = new Vector3D<float>(float.MinValue);
        foreach (var v in mesh.Vertices)
        {
            min = Vector3D.Min(min, v.Position);
            max = Vector3D.Max(max, v.Position);
        }
        return (min, max);
    }

    [Fact]
    public void BinaryStl_ExportsWorldSpaceMillimetres_AndRoundTrips()
    {
        var cube = SceneObjectViewModel.CreateCube("Cube");
        cube.PositionX = 1f;
        cube.ScaleX = 2f; // world X spans 0..3 m
        string path = TempFile(".stl");
        try
        {
            new ModelExporterService().ExportStl(path, new[] { cube });
            byte[] bytes = File.ReadAllBytes(path);
            uint triangles = BitConverter.ToUInt32(bytes, 80);
            Assert.Equal(12u, triangles);
            Assert.Equal(84 + 50 * 12, bytes.Length);

            var imported = new ModelImporterService().ImportModel(path, new SceneService());
            Assert.Single(imported);
            Assert.Equal("vp-mesh", imported[0].Name.Substring(0, 7));
            var mesh = imported[0].SceneObject.MeshBlueprint!;
            Assert.Equal(36, mesh.Indices.Length);
            var (min, max) = MeshBounds(mesh);
            Assert.Equal(0f, min.X, 2);
            Assert.Equal(2f, max.X, 2); // 1 m cube scaled ×2 around X = 1 → spans 0..2 m
            Assert.Equal(1f, max.Y - min.Y, 2);
            Assert.Equal(1f, max.Z - min.Z, 2);
            Assert.All(mesh.Vertices, v => Assert.True(v.Normal.LengthSquared > 0.5f));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void AsciiStl_ImportsAndScalesMillimetresToMetres()
    {
        string path = TempFile(".stl");
        try
        {
            string text = string.Join("\n",
                "solid plate",
                "facet normal 0 0 1",
                "outer loop",
                "vertex 0 0 0",
                "vertex 100 0 0",
                "vertex 0 200 0",
                "endloop",
                "endfacet",
                "facet normal 0 0 1",
                "outer loop",
                "vertex 100 0 0",
                "vertex 100 200 0",
                "vertex 0 200 0",
                "endloop",
                "endfacet",
                "endsolid plate");
            File.WriteAllText(path, text, new UTF8Encoding(false));

            var vm = MeshFileService.ImportStl(path);
            var mesh = vm.SceneObject.MeshBlueprint!;
            Assert.Equal(6, mesh.Indices.Length);
            var (min, max) = MeshBounds(mesh);
            Assert.Equal(0.1f, max.X, 4);
            Assert.Equal(0.2f, max.Y, 4);
            Assert.Equal(0f, min.Z, 4);
            Assert.All(mesh.Vertices, v => Assert.True(v.Normal.Z > 0.99f));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void BinaryStl_WithZeroFacetNormals_ComputesNormalsFromWinding()
    {
        string path = TempFile(".stl");
        try
        {
            using (var fs = File.Create(path))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(new byte[80]);
                bw.Write(1u);
                // zero normal; triangle in XY plane (mm)
                for (int i = 0; i < 3; i++) bw.Write(0f);
                foreach (var p in new[] { (0f, 0f, 0f), (10f, 0f, 0f), (0f, 10f, 0f) })
                {
                    bw.Write(p.Item1); bw.Write(p.Item2); bw.Write(p.Item3);
                }
                bw.Write((ushort)0);
            }

            var vm = MeshFileService.ImportStl(path);
            var mesh = vm.SceneObject.MeshBlueprint!;
            Assert.Equal(3, mesh.Indices.Length);
            Assert.All(mesh.Vertices, v => Assert.True(v.Normal.Z > 0.99f));
            var (min, max) = MeshBounds(mesh);
            Assert.Equal(0.01f, max.X, 4);
            Assert.Equal(0.01f, max.Y, 4);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ObjImport_HandlesQuadsNegativeIndicesMaterialsAndScale()
    {
        string path = TempFile(".obj");
        string mtlPath = Path.ChangeExtension(path, ".mtl");
        try
        {
            File.WriteAllText(mtlPath, "newmtl Red\nKd 0.8 0.1 0.15\n", new UTF8Encoding(false));
            string obj = string.Join("\n",
                "# sample",
                "mtllib " + Path.GetFileName(mtlPath),
                "o Panel",
                "usemtl Red",
                "v 0 0 0",
                "v 100 0 0",
                "v 100 50 0",
                "v 0 50 0",
                "vt 0 0",
                "vt 1 0",
                "vt 1 1",
                "vt 0 1",
                "f -4/-4 -3/-3 -2/-2 -1/-1");
            File.WriteAllText(path, obj, new UTF8Encoding(false));

            var imported = new ModelImporterService().ImportModel(path, new SceneService());
            Assert.Single(imported);
            var vm = imported[0];
            Assert.Equal("Panel", vm.Name);
            var mesh = vm.SceneObject.MeshBlueprint!;
            Assert.Equal(6, mesh.Indices.Length); // quad → two triangles
            var (min, max) = MeshBounds(mesh);
            Assert.Equal(0f, min.X, 4);
            Assert.Equal(0.1f, max.X, 4);
            Assert.Equal(0.05f, max.Y, 4);
            Assert.Equal(0.8f, vm.AlbedoR, 3);
            Assert.Equal(0.1f, vm.AlbedoG, 3);
            Assert.Equal(0.15f, vm.AlbedoB, 3);
            // No vn in the file → smooth normals computed from face winding (+Z).
            Assert.All(mesh.Vertices, v => Assert.True(v.Normal.Z > 0.99f));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(mtlPath)) File.Delete(mtlPath);
        }
    }

    [Fact]
    public void ObjImport_SplitsObjectsByMaterial_AndUsesSuppliedNormals()
    {
        string path = TempFile(".obj");
        try
        {
            string obj = string.Join("\n",
                "v 0 0 0", "v 10 0 0", "v 10 10 0",
                "vn 0 0 -1",
                "o A", "usemtl One",
                "f 1//1 2//1 3//1",
                "o B", "usemtl Two",
                "f 1//1 2//1 3//1");
            File.WriteAllText(path, obj, new UTF8Encoding(false));

            var imported = MeshFileService.Import(path);
            Assert.Equal(2, imported.Count);
            Assert.Equal(new[] { "A", "B" }, imported.Select(v => v.Name).ToArray());
            Assert.All(imported, vm => Assert.Equal(3, vm.SceneObject.MeshBlueprint!.Indices.Length));
            Assert.All(imported, vm => Assert.True(vm.SceneObject.MeshBlueprint!.Vertices[0].Normal.Z < -0.99f));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ObjExport_WritesMtlAndRoundTripsWorldTransformAndColor()
    {
        var part = SceneObjectViewModel.CreateParametric("Part", ParametricPrimitive.CreateBox(0.4f, 0.2f, 0.3f, 0.02f));
        part.PositionX = 1f;
        part.PositionY = 0.5f;
        part.RotationY = 90f;
        part.AlbedoR = 0.2f;
        part.AlbedoG = 0.6f;
        part.AlbedoB = 0.9f;
        var expected = part.WorldBounds!.Value;

        string path = TempFile(".obj");
        string mtlPath = Path.ChangeExtension(path, ".mtl");
        try
        {
            new ModelExporterService().ExportObj(path, new[] { part });
            Assert.True(File.Exists(path));
            Assert.True(File.Exists(mtlPath));
            string objText = File.ReadAllText(path);
            Assert.Contains("mtllib", objText);
            Assert.Contains("o Part", objText);
            Assert.Contains("Kd 0.2 0.6 0.9", File.ReadAllText(mtlPath));

            var imported = new ModelImporterService().ImportModel(path, new SceneService());
            Assert.Single(imported);
            var bounds = imported[0].WorldBounds!.Value;
            Assert.Equal(expected.Min.X, bounds.Min.X, 2);
            Assert.Equal(expected.Max.X, bounds.Max.X, 2);
            Assert.Equal(expected.Min.Y, bounds.Min.Y, 2);
            Assert.Equal(expected.Max.Y, bounds.Max.Y, 2);
            Assert.Equal(expected.Min.Z, bounds.Min.Z, 2);
            Assert.Equal(expected.Max.Z, bounds.Max.Z, 2);
            Assert.Equal(0.2f, imported[0].AlbedoR, 2);
            Assert.Equal(0.6f, imported[0].AlbedoG, 2);
            Assert.Equal(0.9f, imported[0].AlbedoB, 2);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(mtlPath)) File.Delete(mtlPath);
        }
    }

    [Fact]
    public void Exporters_ThrowOnEmptyScene()
    {
        string stl = TempFile(".stl");
        string obj = TempFile(".obj");
        var scene = new SceneService();
        var light = new SceneObject { Name = "Light" };
        light.SetCustomProperty("Light", new Graphics.Core.DirectionalLight());
        scene.AddExisting(new SceneObjectViewModel(light));
        try
        {
            Assert.Throws<InvalidDataException>(() => MeshFileService.ExportStl(stl, scene.SceneObjects.ToList()));
            Assert.Throws<InvalidDataException>(() => MeshFileService.ExportObj(obj, scene.SceneObjects.ToList()));
        }
        finally
        {
            if (File.Exists(stl)) File.Delete(stl);
            if (File.Exists(obj)) File.Delete(obj);
            string mtl = Path.ChangeExtension(obj, ".mtl");
            if (File.Exists(mtl)) File.Delete(mtl);
        }
    }

    [Fact]
    public void EmptyStlFile_ThrowsInvalidData()
    {
        string path = TempFile(".stl");
        try
        {
            string ascii = "solid empty\nendsolid empty";
            File.WriteAllText(path, ascii, new UTF8Encoding(false));
            Assert.Throws<InvalidDataException>(() => MeshFileService.ImportStl(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
