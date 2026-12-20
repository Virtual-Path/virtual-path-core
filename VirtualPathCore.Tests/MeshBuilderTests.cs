using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using Vec = Silk.NET.Maths.Vector3D<float>;

namespace VirtualPathCore.Tests;

public class MeshBuilderTests
{
    [Fact]
    public void BeveledBox_SharesPositionsAndWindsEveryTriangleOutward()
    {
        var center = new Vec(4, -3, 2);
        var builder = new MeshBuilder();
        builder.AddBox(center, new Vec(2, 3, 4), bevel: 0.25f);
        var mesh = BuildAndCheck(builder);

        // Each corner has three positions, shared by faces with distinct normals.
        Assert.Equal(24, mesh.Vertices.Select(v => v.Position).Distinct().Count());
        Assert.Equal(44, mesh.Indices.Length / 3); // 6 faces, 12 bevels, 8 corners
        for (int i = 0; i < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]].Position;
            var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            var face = Vector3D.Cross(b - a, c - a);
            var centroid = (a + b + c) / 3f;
            Assert.True(Vector3D.Dot(face, centroid - center) > 0, $"Triangle {i / 3} faces inward.");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Lathe_NormalsPointAwayFromSolidMaterial(bool hollow)
    {
        const float outerRadius = 2, innerRadius = 1;
        var builder = new MeshBuilder();
        if (hollow)
            builder.AddTube(Vec.Zero, outerRadius, innerRadius, height: 4);
        else
            builder.AddCylinder(Vec.Zero, outerRadius, height: 4);

        var mesh = BuildAndCheck(builder);
        Assert.Contains(mesh.Vertices, v => v.Normal == Vec.UnitY);
        Assert.Contains(mesh.Vertices, v => v.Normal == -Vec.UnitY);
        var walls = mesh.Vertices.Where(v => v.Normal.Y == 0).ToArray();
        Assert.Contains(walls, v => Vector3D.Dot(v.Position, v.Normal) > 0);
        if (hollow)
            Assert.Contains(walls, v => Vector3D.Dot(v.Position, v.Normal) < 0);

        foreach (var v in mesh.Vertices)
        {
            if (v.Normal.Y != 0)
            {
                Assert.Equal(MathF.Sign(v.Position.Y) * Vec.UnitY, v.Normal);
                continue;
            }

            var radial = new Vec(v.Position.X, 0, v.Position.Z);
            float radius = MathF.Sqrt(Vector3D.Dot(radial, radial));
            bool bore = hollow && radius < (innerRadius + outerRadius) / 2;
            Assert.Equal(bore ? innerRadius : outerRadius, radius, precision: 4);
            float alignment = Vector3D.Dot(Vector3D.Normalize(radial), v.Normal);
            Assert.True(bore ? alignment < -0.999f : alignment > 0.999f);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TubePath_EmitsTwoTrianglesPerSideAndOptionalEndCaps(bool caps)
    {
        const int sides = 8;
        var path = new[] { Vec.Zero, new Vec(0, 2, 0), new Vec(2, 2, 0) };
        var builder = new MeshBuilder();
        builder.AddTubePath(path, radius: 0.2f, sides: sides, caps: caps);
        var mesh = BuildAndCheck(builder);

        int wallTriangles = (path.Length - 1) * sides * 2;
        Assert.Equal(wallTriangles + (caps ? 2 * sides : 0), mesh.Indices.Length / 3);
        Assert.Equal(caps, mesh.Vertices.Any(v => v.Position == path[0] && v.Normal == -Vec.UnitY));
        Assert.Equal(caps, mesh.Vertices.Any(v => v.Position == path[^1] && v.Normal == Vec.UnitX));
    }

    [Fact]
    public void PrismY_HasTwoSideTrianglesAndTwoCapTrianglesPerSide()
    {
        const int sides = 6;
        var builder = new MeshBuilder();
        builder.AddPrismY(Vec.Zero, sides, circumRadius: 1, height: 2);
        var mesh = BuildAndCheck(builder);
        Assert.Equal(4 * sides, mesh.Indices.Length / 3);
        Assert.Equal(3 * sides, mesh.Indices.Count(i => mesh.Vertices[i].Normal == Vec.UnitY));
        Assert.Equal(3 * sides, mesh.Indices.Count(i => mesh.Vertices[i].Normal == -Vec.UnitY));
    }

    [Theory]
    [InlineData("torus")]
    [InlineData("sphere")]
    [InlineData("bar")]
    public void Build_ReproducesIdenticalVerticesAndIndices(string primitive)
    {
        MeshData CreateMesh()
        {
            var builder = new MeshBuilder();
            switch (primitive)
            {
                case "torus": builder.AddTorus(Vec.Zero, mainRadius: 2, tubeRadius: 0.25f); break;
                case "sphere": builder.AddSphere(Vec.UnitY, radius: 0.5f); break;
                case "bar": builder.AddBar(Vec.Zero, Vec.UnitY, width: 0.2f, depth: 0.2f); break;
                default: throw new ArgumentOutOfRangeException(nameof(primitive));
            }
            return BuildAndCheck(builder);
        }

        var first = CreateMesh();
        var second = CreateMesh();
        Assert.Equal(first.Indices, second.Indices);
        Assert.Equal(first.Vertices, second.Vertices);
    }

    private static MeshData BuildAndCheck(MeshBuilder builder)
    {
        var mesh = builder.Build();
        Assert.NotEmpty(mesh.Vertices);
        Assert.NotEmpty(mesh.Indices);
        Assert.Equal(0, mesh.Indices.Length % 3);
        Assert.All(mesh.Indices, i => Assert.True(i < mesh.Vertices.Length, $"Invalid vertex index {i}."));
        foreach (var v in mesh.Vertices)
        {
            Assert.True(float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Position.Z));
            float length = MathF.Sqrt(Vector3D.Dot(v.Normal, v.Normal));
            Assert.True(float.IsFinite(length));
            Assert.InRange(length, 0.98f, 1.02f);
        }
        return mesh;
    }
}
