using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class EditorRegressionTests
{
    [Theory]
    [InlineData("cube")]
    [InlineData("sphere")]
    [InlineData("cylinder")]
    [InlineData("cone")]
    [InlineData("torus")]
    public void Primitives_Should_HaveOutwardWinding(string primitive)
    {
        var (vertices, indices) = BuildPrimitive(primitive);
        Assert.NotEmpty(indices);

        for (int i = 0; i + 2 < indices.Length; i += 3)
        {
            var a = vertices[indices[i]].Position;
            var b = vertices[indices[i + 1]].Position;
            var c = vertices[indices[i + 2]].Position;
            var faceNormal = Vector3D.Cross(b - a, c - a);
            if (faceNormal.X == 0 && faceNormal.Y == 0 && faceNormal.Z == 0)
                continue;

            var averageNormal =
                vertices[indices[i]].Normal +
                vertices[indices[i + 1]].Normal +
                vertices[indices[i + 2]].Normal;

            float dot = Vector3D.Dot(Vector3D.Normalize(faceNormal), Vector3D.Normalize(averageNormal));
            Assert.True(dot > 0.001f,
                $"{primitive} triangle {i / 3} is wound inward (dot={dot:F4}).");
        }
    }

    [Fact]
    public void CylinderAndCone_Should_BeYUp()
    {
        MeshFactory.GetCylinder(out var cylinder, out _);
        Assert.InRange(cylinder.Min(v => v.Position.Y), -0.5001f, -0.4999f);
        Assert.InRange(cylinder.Max(v => v.Position.Y), 0.4999f, 0.5001f);

        MeshFactory.GetCone(out var cone, out _);
        Assert.InRange(cone.Max(v => v.Position.Y), 0.4999f, 0.5001f);
        Assert.InRange(cone.Min(v => v.Position.Y), -0.5001f, -0.4999f);
    }

    [Fact]
    public void BundledSphereGlb_Should_ImportWithValidIndices()
    {
        string path = Path.Combine(FindSolutionRoot(), "VirtualPathCore", "Resources", "Models", "Sphere.glb");
        Assert.True(File.Exists(path), $"missing test asset: {path}");

        var roots = new ModelImporterService().ImportModel(path, new SceneService());
        Assert.NotEmpty(roots);

        int meshObjects = 0;
        foreach (var vm in Flatten(roots))
        {
            var mesh = vm.SceneObject.MeshBlueprint;
            if (mesh == null)
                continue;

            meshObjects++;
            Assert.NotEmpty(mesh.Indices);
            Assert.All(mesh.Indices, index => Assert.True(index < mesh.Vertices.Length,
                $"index {index} is outside {mesh.Vertices.Length} vertices"));
            Assert.All(mesh.Vertices, v => Assert.True(float.IsFinite(v.Normal.X + v.Normal.Y + v.Normal.Z)));
        }

        Assert.True(meshObjects > 0, "the bundled GLB produced no meshes");
    }

    [Fact]
    public void Cube_Should_RoundTripThroughGltfExporterAndImporter()
    {
        var cube = SceneObjectViewModel.CreateCube("RoundTrip");
        cube.PositionX = 2.5f;
        cube.PositionY = -1.25f;
        cube.PositionZ = 3f;

        string path = Path.Combine(Path.GetTempPath(), $"vp-export-{Guid.NewGuid():N}.gltf");
        try
        {
            new ModelExporterService().ExportScene(path, new[] { cube });

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            Assert.True(root.TryGetProperty("meshes", out var meshes));
            Assert.Equal(1, meshes.GetArrayLength());
            Assert.True(root.TryGetProperty("nodes", out var nodes));
            Assert.Equal(1, nodes.GetArrayLength());
            Assert.True(nodes[0].TryGetProperty("translation", out var translation));
            Assert.Equal(2.5f, translation[0].GetSingle(), 3);
            Assert.Equal(-1.25f, translation[1].GetSingle(), 3);

            var imported = new ModelImporterService().ImportModel(path, new SceneService());
            Assert.Single(imported);
            Assert.Equal(2.5f, imported[0].PositionX, 3);
            Assert.Equal(-1.25f, imported[0].PositionY, 3);
            Assert.NotNull(imported[0].SceneObject.MeshBlueprint);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Project_Should_RoundTripSceneGraph()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("SavedCube");
        cube.PositionX = 4f;
        cube.ScaleY = 2f;
        cube.SceneObject.Material!.Metallic = 0.7f;

        var child = SceneObjectViewModel.CreateSphere("Child");
        child.PositionY = 1f;
        cube.AddChildViewModel(child);
        scene.SubscribeTo(child);

        string path = Path.Combine(Path.GetTempPath(), $"vp-project-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects);
            var roots = ProjectService.Load(path);

            Assert.Single(roots);
            Assert.Equal("SavedCube", roots[0].Name);
            Assert.Equal(4f, roots[0].PositionX, 3);
            Assert.Equal(2f, roots[0].ScaleY, 3);
            Assert.Equal(0.7f, roots[0].SceneObject.Material!.Metallic, 3);
            Assert.Single(roots[0].Children);
            Assert.Equal("Child", roots[0].Children[0].Name);
            Assert.NotNull(roots[0].SceneObject.MeshBlueprint);
            Assert.NotNull(roots[0].Children[0].SceneObject.MeshBlueprint);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Project_Should_RoundTripAnimationKeyframes()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("Animated");
        var animation = new AnimationService();
        animation.AddKeyframe(cube.SceneObject, 1.5,
            new Vector3D<float>(1, 2, 3),
            Quaternion<float>.Identity,
            Vector3D<float>.One);
        scene.Animation = animation;

        string path = Path.Combine(Path.GetTempPath(), $"vp-anim-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects, animation);
            var loaded = ProjectService.LoadWithKeyframes(path);
            Assert.Single(loaded.Roots);
            Assert.Single(loaded.Keyframes);
            Assert.Equal(1.5, loaded.Keyframes[0].Time, 3);
            Assert.Equal(1f, loaded.Keyframes[0].Position[0], 3);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void TransformAndMaterialChanges_ShouldBeUndoable()
    {
        var scene = new SceneService();
        var vm = scene.AddCube("Editable");
        var manager = UndoRedoManager.Instance;
        manager.Clear();
        manager.RecordingEnabled = true;

        try
        {
            vm.PositionX = 5f;
            vm.Metallic = 0.8f;
            Assert.Equal(5f, vm.PositionX, 3);
            Assert.Equal(0.8f, vm.Metallic, 3);

            manager.Undo();
            Assert.Equal(5f, vm.PositionX, 3);
            Assert.Equal(0.1f, vm.Metallic, 3);

            manager.Undo();
            Assert.Equal(0f, vm.PositionX, 3);
            Assert.Equal(0.1f, vm.Metallic, 3);

            manager.Redo();
            Assert.Equal(5f, vm.PositionX, 3);
            Assert.Equal(0.1f, vm.Metallic, 3);

            manager.Redo();
            Assert.Equal(5f, vm.PositionX, 3);
            Assert.Equal(0.8f, vm.Metallic, 3);
        }
        finally
        {
            manager.RecordingEnabled = false;
            manager.Clear();
        }
    }

    [Fact]
    public void AddAndDeleteCommands_ShouldRestoreObjects()
    {
        var scene = new SceneService();
        var vm = SceneObjectViewModel.CreateCube("Undoable");
        var manager = UndoRedoManager.Instance;
        manager.Clear();

        manager.Execute(new AddObjectCommand(scene, vm));
        Assert.Single(scene.SceneObjects);
        Assert.True(manager.CanUndo);

        manager.Undo();
        Assert.Empty(scene.SceneObjects);
        Assert.True(manager.CanRedo);

        manager.Redo();
        Assert.Single(scene.SceneObjects);

        manager.Execute(new DeleteObjectCommand(scene, vm));
        Assert.Empty(scene.SceneObjects);

        manager.Undo();
        Assert.Single(scene.SceneObjects);

        manager.Clear();
    }

    [Fact]
    public void Reparenting_ShouldRejectCyclesAndRestoreRoot()
    {
        var scene = new SceneService();
        var parent = scene.AddCube("Parent");
        var child = scene.AddCube("Child");

        Assert.True(scene.ReparentObject(child, parent));
        Assert.Single(scene.SceneObjects);
        Assert.Single(parent.Children);

        Assert.False(scene.ReparentObject(parent, child));

        Assert.True(scene.ReparentObject(child, null));
        Assert.Equal(2, scene.SceneObjects.Count);
        Assert.Empty(parent.Children);
    }

    [Fact]
    public void UndoStack_Should_KeepNewestCommandsWhenTrimming()
    {
        var manager = UndoRedoManager.Instance;
        manager.Clear();

        int value = 0;
        for (int i = 1; i <= 105; i++)
        {
            int next = i;
            manager.Execute(new DelegateCommand(() => value = next, () => value = next));
        }

        manager.Undo();
        Assert.Equal(105, value);

        manager.Clear();
    }

    private static IEnumerable<SceneObjectViewModel> Flatten(IEnumerable<SceneObjectViewModel> roots)
    {
        foreach (var root in roots)
        {
            yield return root;
            foreach (var child in Flatten(root.Children))
                yield return child;
        }
    }

    private static (Vertex[] Vertices, uint[] Indices) BuildPrimitive(string name)
    {
        switch (name)
        {
            case "cube": MeshFactory.GetCube(out var cv, out var ci); return (cv, ci);
            case "sphere": MeshFactory.GetSphere(out var sv, out var si); return (sv, si);
            case "cylinder": MeshFactory.GetCylinder(out var yv, out var yi); return (yv, yi);
            case "cone": MeshFactory.GetCone(out var kv, out var ki); return (kv, ki);
            case "torus": MeshFactory.GetTorus(out var tv, out var ti); return (tv, ti);
            default: throw new ArgumentOutOfRangeException(nameof(name));
        }
    }

    private static string FindSolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPathCore.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new DirectoryNotFoundException("Could not locate VirtualPathCore.sln.");
    }

    private sealed class DelegateCommand : IUndoableCommand
    {
        private readonly Action _execute;
        private readonly Action _undo;

        public DelegateCommand(Action execute, Action undo)
        {
            _execute = execute;
            _undo = undo;
        }

        public string Description => "test";
        public void Execute() => _execute();
        public void Undo() => _undo();
    }
}
