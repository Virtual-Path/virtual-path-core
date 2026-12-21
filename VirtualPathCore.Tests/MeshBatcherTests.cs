using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class MeshBatcherTests
{
    [Fact]
    public void BuildPlan_GroupsByMaterialAndMergesGeometry()
    {
        var scene = new SceneService();
        var a = scene.AddCube("A");
        var b = scene.AddCube("B");
        var c = scene.AddCube("C");
        c.Metallic = 0.9f;
        var d = scene.AddCube("D");
        d.AlbedoMapPath = "textures/albedo.png";

        var objects = scene.SceneObjects.Select(v => v.SceneObject).ToList();
        var plan = MeshBatcher.BuildPlan(objects);

        Assert.Equal(2, plan.Batches.Count);
        Assert.Equal(3, plan.BatchedObjects);

        var defaultBatch = plan.Batches.Single(x => x.Material.Metallic == 0.1f);
        Assert.Equal(2, defaultBatch.SourceObjects);
        Assert.Equal(24, defaultBatch.Indices.Length / 3); // two cubes * 12 triangles
        Assert.Equal(72, defaultBatch.Vertices.Length);    // two cubes * 36 vertices
        Assert.All(defaultBatch.Indices, i => Assert.True(i < defaultBatch.Vertices.Length));

        var metallicBatch = plan.Batches.Single(x => x.Material.Metallic == 0.9f);
        Assert.Equal(1, metallicBatch.SourceObjects);
        Assert.Equal(12, metallicBatch.Indices.Length / 3);

        var onlyUnbatched = Assert.Single(plan.Unbatched);
        Assert.Same(d.SceneObject, onlyUnbatched);
    }

    [Fact]
    public void BuildPlan_TransformsVerticesToWorldSpaceAndKeepsNormalsUnitLength()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Moved");
        cube.PositionX = 10f;
        cube.PositionY = 2f;
        cube.RotationY = 90f;
        cube.ScaleX = 2f;

        var plan = MeshBatcher.BuildPlan(new[] { cube.SceneObject });
        var batch = Assert.Single(plan.Batches);
        var source = cube.SceneObject.MeshBlueprint!;
        var world = cube.SceneObject.Transform.WorldMatrix;

        Assert.Equal(source.Vertices.Length, batch.Vertices.Length);
        Assert.Equal(source.Indices, batch.Indices);
        for (int i = 0; i < source.Vertices.Length; i++)
        {
            var expected = Vector3D.Transform(source.Vertices[i].Position, world);
            var actual = batch.Vertices[i].Position;
            Assert.Equal(expected.X, actual.X, 3);
            Assert.Equal(expected.Y, actual.Y, 3);
            Assert.Equal(expected.Z, actual.Z, 3);
        }

        foreach (var vertex in batch.Vertices)
            Assert.InRange(vertex.Normal.Length, 0.98f, 1.02f);

        // Non-uniform scale + 90° yaw must move the geometry away from the origin.
        Assert.Contains(batch.Vertices, v => v.Position.X > 8f);
    }

    [Fact]
    public void BuildPlan_SkipsInactiveObjectsAndKeepsExcludedObjectsUnbatched()
    {
        var scene = new SceneService();
        scene.AddCube("Batched");
        var hidden = scene.AddCube("Hidden");
        hidden.IsVisible = false;
        var selected = scene.AddCube("Selected");

        var objects = scene.SceneObjects.Select(v => v.SceneObject).ToList();
        var plan = MeshBatcher.BuildPlan(objects, o => ReferenceEquals(o, selected.SceneObject));

        var batch = Assert.Single(plan.Batches);
        Assert.Equal(1, batch.SourceObjects);
        Assert.Equal(1, plan.BatchedObjects);
        var unbatched = Assert.Single(plan.Unbatched);
        Assert.Same(selected.SceneObject, unbatched);
        Assert.DoesNotContain(hidden.SceneObject, plan.Unbatched);
    }

    [Fact]
    public void BuildPlan_ObjectsWithoutMaterialOrGeometryAreHandledSeparately()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Cube");
        var noMaterial = new SceneObject(cube.SceneObject.MeshBlueprint!) { Name = "NoMaterial", Material = null };
        var empty = new SceneObject { Name = "Empty" };

        var plan = MeshBatcher.BuildPlan(new[] { cube.SceneObject, noMaterial, empty });

        Assert.Single(plan.Batches);
        var unbatched = Assert.Single(plan.Unbatched);
        Assert.Same(noMaterial, unbatched);
    }

    [Fact]
    public void BuildPlan_IsDeterministicForSameInput()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        scene.AddSphere("B");
        scene.AddCylinder("C");
        var objects = scene.SceneObjects.Select(v => v.SceneObject).ToList();

        var first = MeshBatcher.BuildPlan(objects);
        var second = MeshBatcher.BuildPlan(objects);

        Assert.Equal(first.Batches.Count, second.Batches.Count);
        for (int i = 0; i < first.Batches.Count; i++)
        {
            Assert.Equal(first.Batches[i].Material, second.Batches[i].Material);
            Assert.Equal(first.Batches[i].Indices, second.Batches[i].Indices);
            Assert.Equal(first.Batches[i].Vertices, second.Batches[i].Vertices);
        }
    }

    [Fact]
    public void BuildPlan_EmptyInput_ReturnsEmptyPlan()
    {
        var plan = MeshBatcher.BuildPlan(Array.Empty<SceneObject>());
        Assert.Empty(plan.Batches);
        Assert.Empty(plan.Unbatched);
        Assert.Equal(0, plan.BatchedObjects);
    }
}
