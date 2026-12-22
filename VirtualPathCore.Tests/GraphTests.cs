using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Graph;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class GraphTests
{
    // ---------- helpers ----------

    private static GraphNodeData AddNode(GraphDocument doc, string type, double x = 0, double y = 0, params (string Key, string Value)[] parameters)
    {
        var node = NodeRegistry.CreateNode(type, x, y);
        foreach (var (key, value) in parameters)
            node.Parameters[key] = value;
        doc.Nodes.Add(node);
        return node;
    }

    private static void Connect(GraphDocument doc, GraphNodeData from, string fromPort, GraphNodeData to, string toPort)
        => doc.Connections.Add(new GraphConnectionData { FromNode = from.Id, FromPort = fromPort, ToNode = to.Id, ToPort = toPort });

    private static GraphDocument SceneDoc(params (string Type, (string, string)[] Params)[] nodes)
    {
        var doc = new GraphDocument();
        var output = AddNode(doc, NodeRegistry.SceneOutputType, 600, 0);
        GraphNodeData? previous = null;
        GraphNodeData? last = null;
        int i = 0;
        foreach (var (type, parameters) in nodes)
        {
            var node = AddNode(doc, type, 100 + i * 150, 100, parameters);
            if (previous != null)
                Connect(doc, previous, "out", node, "in");
            previous = node;
            last = node;
            i++;
        }
        if (last != null)
            Connect(doc, last, "out", output, "a");
        return doc;
    }

    private static GraphEvaluationResult Eval(GraphDocument doc) => SceneGraphEvaluator.Evaluate(doc);

    private static void AssertNoErrors(GraphEvaluationResult result)
        => Assert.True(result.Errors.Count == 0, "unexpected errors: " + string.Join("; ", result.Errors));

    // ---------- scene graph ----------

    [Fact]
    public void DefaultSceneGraph_BakesParametricBox()
    {
        var doc = NodeRegistry.CreateDefaultSceneGraph();
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Single(result.Items);
        var item = result.Items[0];
        Assert.Equal("Box", item.Name);
        Assert.NotNull(item.Parametric);
        Assert.Equal(ParametricKind.Box, item.Parametric!.Kind);
        var bounds = GraphGeometry.GetWorldBounds(item);
        Assert.Equal(0.6f, bounds.Size.X, 3);
        Assert.Equal(0.4f, bounds.Size.Y, 3);
        Assert.Equal(0.4f, bounds.Size.Z, 3);
    }

    [Fact]
    public void EmptySceneGraph_ReportsMissingOutput()
    {
        var result = Eval(new GraphDocument());
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("SceneOutput") || e.Contains("NgErrNoOutput"));
    }

    [Theory]
    [InlineData("Box", 0.6f, 0.4f, 0.4f)]
    [InlineData("Cylinder", 0.3f, 0.4f, 0.3f)]
    [InlineData("Tube", 0.3f, 0.3f, 0.3f)]
    [InlineData("Prism", 0.3f, 0.3f, 0.2598f)]
    [InlineData("Cube", 1f, 1f, 1f)]
    [InlineData("Sphere", 1f, 1f, 1f)]
    public void PrimitiveNodes_ProduceExpectedBounds(string type, float sx, float sy, float sz)
    {
        var result = Eval(SceneDoc((type, Array.Empty<(string, string)>())));
        AssertNoErrors(result);
        Assert.Single(result.Items);
        var bounds = GraphGeometry.GetWorldBounds(result.Items[0]);
        Assert.Equal(sx, bounds.Size.X, 2);
        Assert.Equal(sy, bounds.Size.Y, 2);
        Assert.Equal(sz, bounds.Size.Z, 2);
    }

    [Fact]
    public void TransformNode_AppliesTranslationRotationAndScale()
    {
        var doc = SceneDoc(
            ("Box", Array.Empty<(string, string)>()),
            ("Transform", new[] { ("X", "1"), ("Y", "0.5"), ("Z", "-2"), ("RotY", "90"), ("ScaleX", "2") }));
        var result = Eval(doc);
        AssertNoErrors(result);
        var item = result.Items[0];
        Assert.Equal(1f, item.Position.X, 3);
        Assert.Equal(0.5f, item.Position.Y, 3);
        Assert.Equal(-2f, item.Position.Z, 3);
        Assert.Equal(2f, item.Scale.X, 3);
        // 0.6 m wide box scaled ×2 = 1.2 m; rotated 90° about Y swaps X/Z extents.
        var bounds = GraphGeometry.GetWorldBounds(item);
        Assert.Equal(0.4f, bounds.Size.X, 2);
        Assert.Equal(1.2f, bounds.Size.Z, 2);
        Assert.Equal(1f, bounds.Center.X, 2);
        Assert.Equal(-2f, bounds.Center.Z, 2);
    }

    [Fact]
    public void LinearArray_CreatesSpacedCopies_WithIndependentMaterials()
    {
        var doc = SceneDoc(
            ("Box", Array.Empty<(string, string)>()),
            ("LinearArray", new[] { ("Count", "4"), ("SpacingX", "0.5"), ("SpacingY", "0"), ("SpacingZ", "0") }));
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(4, result.Items.Count);
        Assert.Equal(new[] { "Box", "Box_1", "Box_2", "Box_3" }, result.Items.Select(i => i.Name).ToArray());
        for (int i = 0; i < 4; i++)
            Assert.Equal(i * 0.5f, result.Items[i].Position.X, 3);

        result.Items[0].Material.Albedo = new Vector4D<float>(1f, 0f, 0f, 1f);
        Assert.NotEqual(1f, result.Items[1].Material.Albedo.X);
    }

    [Fact]
    public void CircularArray_RotatesCopiesAroundAxis()
    {
        var doc = SceneDoc(
            ("Box", Array.Empty<(string, string)>()),
            ("Transform", new[] { ("X", "1") }),
            ("CircularArray", new[] { ("Count", "4"), ("TotalAngle", "360"), ("Axis", "Y") }));
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(4, result.Items.Count);
        Assert.Equal(1f, result.Items[0].Position.X, 3);
        Assert.Equal(0f, result.Items[0].Position.Z, 3);
        Assert.Equal(0f, result.Items[1].Position.X, 3);
        Assert.Equal(-1f, result.Items[1].Position.Z, 3);
        Assert.Equal(-1f, result.Items[2].Position.X, 3);
        Assert.Equal(1f, result.Items[3].Position.Z, 3);
    }

    [Fact]
    public void MaterialNode_SetsAlbedoMetallicAndRoughness()
    {
        var doc = SceneDoc(
            ("Box", Array.Empty<(string, string)>()),
            ("Material", new[] { ("R", "0.9"), ("G", "0.1"), ("B", "0.2"), ("Metallic", "0.8"), ("Roughness", "0.25") }));
        var result = Eval(doc);
        AssertNoErrors(result);
        var m = result.Items[0].Material;
        Assert.Equal(0.9f, m.Albedo.X, 3);
        Assert.Equal(0.1f, m.Albedo.Y, 3);
        Assert.Equal(0.2f, m.Albedo.Z, 3);
        Assert.Equal(0.8f, m.Metallic, 3);
        Assert.Equal(0.25f, m.Roughness, 3);
    }

    [Fact]
    public void Group_Align_AndDropToFloor_WorkOnMultipleStreams()
    {
        var doc = new GraphDocument();
        var output = AddNode(doc, NodeRegistry.SceneOutputType);
        var boxA = AddNode(doc, "Box", 0, 0, ("SizeX", "0.4"), ("SizeY", "0.4"), ("SizeZ", "0.4"));
        var moveA = AddNode(doc, "Transform", 100, 0, ("Y", "2"));
        var boxB = AddNode(doc, "Box", 0, 100, ("SizeX", "0.4"), ("SizeY", "0.4"), ("SizeZ", "0.4"));
        var moveB = AddNode(doc, "Transform", 100, 100, ("Y", "0.5"));
        var group = AddNode(doc, "Group", 200, 50);
        var align = AddNode(doc, "Align", 300, 50, ("Axis", "Y"), ("Edge", "Min"));
        var drop = AddNode(doc, "DropToFloor", 400, 50);
        Connect(doc, boxA, "out", moveA, "in");
        Connect(doc, boxB, "out", moveB, "in");
        Connect(doc, moveA, "out", group, "a");
        Connect(doc, moveB, "out", group, "b");
        Connect(doc, group, "out", align, "in");
        Connect(doc, align, "out", drop, "in");
        Connect(doc, drop, "out", output, "a");

        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(2, result.Items.Count);
        // After Align Y Min both boxes share the same lowest Y, then DropToFloor puts them on Y = 0.
        foreach (var item in result.Items)
            Assert.Equal(0f, GraphGeometry.GetWorldBounds(item).Min.Y, 3);
        Assert.All(result.Items, i => Assert.Equal(0.2f, i.Position.Y, 3));
        Assert.NotSame(result.Items[0], result.Items[1]);
    }

    [Fact]
    public void Scatter_IsDeterministic_AndRespectsArea()
    {
        var doc = SceneDoc(
            ("Box", Array.Empty<(string, string)>()),
            ("Scatter", new[] { ("Count", "6"), ("Seed", "7"), ("AreaX", "2"), ("AreaZ", "4"), ("RandomYaw", "true"), ("ScaleJitter", "0.2") }));
        var first = Eval(doc);
        var second = Eval(doc);
        AssertNoErrors(first);
        Assert.Equal(6, first.Items.Count);
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(first.Items[i].Position.X, second.Items[i].Position.X, 4);
            Assert.Equal(first.Items[i].Position.Z, second.Items[i].Position.Z, 4);
            Assert.Equal(first.Items[i].Rotation.Y, second.Items[i].Rotation.Y, 4);
            Assert.InRange(first.Items[i].Position.X, -1f, 1f);
            Assert.InRange(first.Items[i].Position.Z, -2f, 2f);
            Assert.InRange(first.Items[i].Scale.X, 0.8f, 1.2f);
        }
        // Different seed produces a different layout.
        doc.Nodes.Single(n => n.Type == "Scatter").SetInt("Seed", 8);
        var other = Eval(doc);
        Assert.NotEqual(first.Items[0].Position.X, other.Items[0].Position.X, 4);
    }

    [Fact]
    public void Cycle_UnknownNode_AndWrongKind_AreReportedAsErrors()
    {
        var doc = new GraphDocument();
        var output = AddNode(doc, NodeRegistry.SceneOutputType);
        var t1 = AddNode(doc, "Transform");
        var t2 = AddNode(doc, "Transform");
        Connect(doc, t1, "out", t2, "in");
        Connect(doc, t2, "out", t1, "in");
        Connect(doc, t1, "out", output, "a");
        var cycle = Eval(doc);
        Assert.False(cycle.Success);
        Assert.Contains(cycle.Errors, e => e.Contains("NgErrCycle"));

        var unknownDoc = new GraphDocument();
        var unknownOutput = AddNode(unknownDoc, NodeRegistry.SceneOutputType);
        var bogus = new GraphNodeData { Type = "NoSuchNode" };
        unknownDoc.Nodes.Add(bogus);
        Connect(unknownDoc, bogus, "out", unknownOutput, "a");
        var unknown = Eval(unknownDoc);
        Assert.Contains(unknown.Errors, e => e.Contains("NgErrUnknownNode"));

        var wrongKind = SceneDoc(("OnStart", Array.Empty<(string, string)>()));
        var wrong = Eval(wrongKind);
        Assert.Contains(wrong.Errors, e => e.Contains("NgErrWrongKind"));
    }

    [Fact]
    public void MultipleSceneOutputs_AreMerged()
    {
        var doc = new GraphDocument();
        var outA = AddNode(doc, NodeRegistry.SceneOutputType);
        var outB = AddNode(doc, NodeRegistry.SceneOutputType);
        var cube = AddNode(doc, "Cube");
        var sphere = AddNode(doc, "Sphere");
        Connect(doc, cube, "out", outA, "a");
        Connect(doc, sphere, "out", outB, "a");
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(2, result.Items.Count);
        Assert.Contains(result.Items, i => i.Name == "Cube");
        Assert.Contains(result.Items, i => i.Name == "Sphere");
    }

    // ---------- logic graph runtime ----------

    private static (SceneService Scene, SceneObject Cube) SceneWithCube()
    {
        var scene = new SceneService();
        var vm = scene.AddCube("Cube");
        return (scene, vm.SceneObject);
    }

    [Fact]
    public void OnStart_MoveInstant_AppliesAndStopRestores()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var start = AddNode(doc, "OnStart");
        var move = AddNode(doc, "Move", 100, 0, ("Target", "Cube"), ("Mode", "To"), ("X", "1"), ("Y", "2"), ("Z", "3"), ("Duration", "0"));
        Connect(doc, start, "out", move, "in");

        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        Assert.Equal(1f, cube.Transform.Position.X, 3);
        Assert.Equal(2f, cube.Transform.Position.Y, 3);
        Assert.Equal(3f, cube.Transform.Position.Z, 3);

        runtime.Stop();
        Assert.Equal(Vector3D<float>.Zero, cube.Transform.Position);
        Assert.False(runtime.IsActive);
    }

    [Fact]
    public void MoveTween_InterpolatesAndCompletes()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var start = AddNode(doc, "OnStart");
        var move = AddNode(doc, "Move", 100, 0, ("Target", "Cube"), ("Mode", "Add"), ("X", "2"), ("Duration", "1"), ("Easing", "Linear"));
        Connect(doc, start, "out", move, "in");

        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        Assert.Equal(1, runtime.ActiveTweenCount);
        runtime.Tick(0.5);
        Assert.Equal(1f, cube.Transform.Position.X, 2);
        Assert.Equal(1, runtime.ActiveTweenCount);
        runtime.Tick(0.25);
        Assert.Equal(1.5f, cube.Transform.Position.X, 2);
        runtime.Tick(0.25);
        Assert.Equal(2f, cube.Transform.Position.X, 3);
        Assert.Equal(0, runtime.ActiveTweenCount);
    }

    [Fact]
    public void RotateAndScaleTweens_UseSequenceOrder()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var start = AddNode(doc, "OnStart");
        var sequence = AddNode(doc, "Sequence", 80, 0);
        var rotate = AddNode(doc, "Rotate", 160, -40, ("Target", "Cube"), ("Y", "90"), ("Duration", "1"));
        var scale = AddNode(doc, "ScaleTween", 160, 60, ("Target", "Cube"), ("X", "2"), ("Y", "2"), ("Z", "2"), ("Duration", "1"));
        Connect(doc, start, "out", sequence, "in");
        Connect(doc, sequence, "a", rotate, "in");
        Connect(doc, sequence, "b", scale, "in");

        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        runtime.Tick(0.5);
        float yawMid = cube.Transform.Rotation.ToEulerAngles().Y * 180f / MathF.PI;
        Assert.InRange(yawMid, 44f, 46f);
        Assert.Equal(1.5f, cube.Transform.Scale.X, 2);

        runtime.Tick(0.5);
        float yawEnd = cube.Transform.Rotation.ToEulerAngles().Y * 180f / MathF.PI;
        Assert.InRange(yawEnd, 89.5f, 90.5f);
        Assert.Equal(2f, cube.Transform.Scale.X, 3);
        Assert.Equal(0, runtime.ActiveTweenCount);

        runtime.Stop();
        Assert.Equal(1f, cube.Transform.Scale.X, 3);
        Assert.Equal(0f, cube.Transform.Rotation.Y, 3);
    }

    [Fact]
    public void OnTime_FiresOnce_WhenTimeReached()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var onTime = AddNode(doc, "OnTime", 0, 0, ("At", "0.5"));
        var color = AddNode(doc, "SetColor", 120, 0, ("Target", "Cube"), ("R", "1"), ("G", "0"), ("B", "0"));
        Connect(doc, onTime, "out", color, "in");

        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        runtime.Tick(0.2);
        Assert.NotEqual(0f, cube.Material!.Albedo.Y, 2); // still orange (G = 0.5)
        runtime.Tick(0.4);
        Assert.Equal(1f, cube.Material.Albedo.X, 3);
        Assert.Equal(0f, cube.Material.Albedo.Y, 3);

        // Change the colour manually; a later tick must not re-fire the one-shot event.
        cube.Material.Albedo = new Vector4D<float>(0f, 1f, 0f, 1f);
        runtime.Tick(1.0);
        Assert.Equal(0f, cube.Material.Albedo.X, 3);
        Assert.Equal(1f, cube.Material.Albedo.Y, 3);
    }

    [Fact]
    public void OnTick_Time_Compare_If_DrivesSetVisible()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var tick = AddNode(doc, "OnTick");
        var compare = AddNode(doc, "Compare", 100, 0, ("Op", ">="), ("B", "1.0"));
        var ifNode = AddNode(doc, "If", 200, 0);
        var hide = AddNode(doc, "SetVisible", 300, 0, ("Target", "Cube"), ("Visible", "false"));
        Connect(doc, tick, "time", compare, "a");
        Connect(doc, compare, "out", ifNode, "condition");
        Connect(doc, tick, "out", ifNode, "in");
        Connect(doc, ifNode, "true", hide, "in");

        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        runtime.Tick(0.4);
        Assert.True(cube.Active);
        runtime.Tick(0.4);
        Assert.True(cube.Active);
        runtime.Tick(0.4); // time = 1.2 >= 1.0
        Assert.False(cube.Active);

        runtime.Stop();
        Assert.True(cube.Active);
    }

    [Fact]
    public void RandomNode_ProducesDeterministicSequence()
    {
        bool[] RunSequence()
        {
            var (scene, cube) = SceneWithCube();
            var doc = new GraphDocument();
            var tick = AddNode(doc, "OnTick");
            var random = AddNode(doc, "Random", 50, 0, ("Min", "0"), ("Max", "1"), ("Seed", "7"));
            var compare = AddNode(doc, "Compare", 150, 0, ("Op", ">"), ("B", "0.5"));
            var ifNode = AddNode(doc, "If", 250, 0);
            var hide = AddNode(doc, "SetVisible", 350, 0, ("Target", "Cube"), ("Visible", "false"));
            Connect(doc, random, "out", compare, "a");
            Connect(doc, compare, "out", ifNode, "condition");
            Connect(doc, tick, "out", ifNode, "in");
            Connect(doc, ifNode, "true", hide, "in");
            var runtime = new VisualScriptRuntime(scene);
            runtime.Configure(doc);
            runtime.Play();
            var states = new List<bool>();
            for (int i = 0; i < 12; i++)
            {
                runtime.Tick(0.1);
                states.Add(cube.Active);
            }
            return states.ToArray();
        }

        var first = RunSequence();
        var second = RunSequence();
        Assert.Equal(first, second);
        Assert.Contains(first, v => !v);
    }

    [Fact]
    public void OnTick_WithoutConnections_DoesNotRequestMoreFrames()
    {
        var (scene, _) = SceneWithCube();
        var doc = new GraphDocument();
        AddNode(doc, "OnTick");
        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        Assert.False(runtime.Tick(0.1));
    }

    [Fact]
    public void Runtime_PauseStopsAdvancing()
    {
        var (scene, cube) = SceneWithCube();
        var doc = new GraphDocument();
        var start = AddNode(doc, "OnStart");
        var move = AddNode(doc, "Move", 100, 0, ("Target", "Cube"), ("X", "2"), ("Duration", "1"));
        Connect(doc, start, "out", move, "in");
        var runtime = new VisualScriptRuntime(scene);
        runtime.Configure(doc);
        runtime.Play();
        runtime.Tick(0.5);
        runtime.Pause();
        Assert.False(runtime.Tick(0.5));
        Assert.Equal(1f, cube.Transform.Position.X, 2);
        runtime.Play();
        runtime.Tick(0.5);
        Assert.Equal(2f, cube.Transform.Position.X, 3);
    }

    [Fact]
    public void DocumentClone_IsDeep()
    {
        var doc = NodeRegistry.CreateDefaultSceneGraph();
        doc.Nodes[0].SetFloat("SizeX", 0.9f);
        var clone = doc.Clone();
        clone.Nodes[0].SetFloat("SizeX", 1.5f);
        clone.Connections.Clear();
        Assert.Equal(0.9f, doc.Nodes[0].GetFloat("SizeX"), 3);
        Assert.Single(doc.Connections);
    }

    [Fact]
    public void ProjectService_RoundTripsGraphs()
    {
        var scene = new SceneService();
        scene.AddCube("Cube");
        var sceneGraph = NodeRegistry.CreateDefaultSceneGraph();
        sceneGraph.Nodes[0].SetFloat("SizeX", 0.75f);
        var logicGraph = new GraphDocument();
        var start = AddNode(logicGraph, "OnStart");
        var move = AddNode(logicGraph, "Move", 100, 0, ("Target", "Cube"), ("X", "1"));
        Connect(logicGraph, start, "out", move, "in");

        string path = Path.Combine(Path.GetTempPath(), $"vp-graph-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects.ToList(), null, "graph", null, sceneGraph, logicGraph);
            var loaded = ProjectService.LoadWithMeasurements(path);
            Assert.NotNull(loaded.SceneGraph);
            Assert.NotNull(loaded.LogicGraph);
            Assert.Equal(2, loaded.SceneGraph!.Nodes.Count);
            Assert.Single(loaded.SceneGraph.Connections);
            Assert.Equal(0.75f, loaded.SceneGraph.Nodes.Single(n => n.Type == "Box").GetFloat("SizeX"), 3);
            Assert.Equal(2, loaded.LogicGraph!.Nodes.Count);
            Assert.Single(loaded.LogicGraph.Connections);
            Assert.Equal("Cube", loaded.LogicGraph.Nodes.Single(n => n.Type == "Move").GetString("Target"));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void Registry_EveryNodeHasLocalizedTitleKey_AndValidDefaults()
    {
        Assert.True(NodeRegistry.All.Count >= 25);
        foreach (var def in NodeRegistry.All)
        {
            Assert.StartsWith("NgNode", def.TitleKey);
            Assert.StartsWith("NgCat", def.CategoryKey);
            Assert.False(string.IsNullOrWhiteSpace(def.DescriptionKey));
            Assert.NotNull(def.EvaluateScene ?? (Delegate?)def.ExecuteLogic ?? (Delegate?)def.EvaluateData);
            var node = NodeRegistry.CreateNode(def.Type, 0, 0);
            foreach (var param in def.Params)
            {
                Assert.True(node.Parameters.ContainsKey(param.Id), $"{def.Type} missing default for {param.Id}");
                if (param.Kind == NodeParamKind.Enum)
                {
                    Assert.NotNull(param.Options);
                    Assert.Contains(param.DefaultValue, param.Options!);
                }
            }
        }
    }

    [Fact]
    public void GraphMath_SlerpAndHash_AreDeterministic()
    {
        var q0 = Quaternion<float>.Identity;
        var q1 = new Vector3D<float>(0f, MathF.PI / 2f, 0f).ToQuaternion();
        var half = GraphMath.Slerp(q0, q1, 0.5f);
        var euler = half.ToEulerAngles();
        Assert.InRange(euler.Y * 180f / MathF.PI, 44f, 46f);
        Assert.Equal(GraphMath.HashToUnit(5, 3), GraphMath.HashToUnit(5, 3));
        Assert.NotEqual(GraphMath.HashToUnit(5, 3), GraphMath.HashToUnit(5, 4));
        Assert.InRange(GraphMath.HashToUnit(123, 999), 0f, 1f);
    }

    // ---------- phase 3 geometry nodes & presets ----------

    [Theory]
    [InlineData("X")]
    [InlineData("Y")]
    [InlineData("Z")]
    public void Mirror_FlipsGeometryAndKeepsOutwardWinding(string axis)
    {
        var doc = new GraphDocument();
        var box = AddNode(doc, "Box", 0, 0, ("SizeX", "0.6"), ("SizeY", "0.4"), ("SizeZ", "0.4"));
        var move = AddNode(doc, "Transform", 100, 0, ("X", "1"), ("Y", "2"), ("Z", "3"));
        var mirror = AddNode(doc, "Mirror", 200, 0, ("Axis", axis));
        var output = AddNode(doc, NodeRegistry.SceneOutputType, 300, 0);
        Connect(doc, box, "out", move, "in");
        Connect(doc, move, "out", mirror, "in");
        Connect(doc, mirror, "out", output, "a");

        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Single(result.Items);
        var item = result.Items[0];
        var bounds = GraphGeometry.GetWorldBounds(item);
        var center = bounds.Center;
        Assert.Equal(axis == "X" ? -1f : 1f, center.X, 3);
        Assert.Equal(axis == "Y" ? -2f : 2f, center.Y, 3);
        Assert.Equal(axis == "Z" ? -3f : 3f, center.Z, 3);
        Assert.Null(item.Parametric);
        Assert.Equal(0.6f, bounds.Size.X, 3);
        Assert.Equal(0.4f, bounds.Size.Y, 3);
        Assert.Equal(0.4f, bounds.Size.Z, 3);

        // Winding must still agree with vertex normals (back-face culling safe).
        var mesh = item.Mesh;
        for (int i = 0; i + 2 < mesh.Indices.Length; i += 3)
        {
            var a = mesh.Vertices[mesh.Indices[i]].Position;
            var b = mesh.Vertices[mesh.Indices[i + 1]].Position;
            var c = mesh.Vertices[mesh.Indices[i + 2]].Position;
            var face = Vector3D.Cross(b - a, c - a);
            var avg = mesh.Vertices[mesh.Indices[i]].Normal + mesh.Vertices[mesh.Indices[i + 1]].Normal + mesh.Vertices[mesh.Indices[i + 2]].Normal;
            Assert.True(Vector3D.Dot(Vector3D.Normalize(face), Vector3D.Normalize(avg)) > 0.001f);
        }
    }

    [Fact]
    public void PathArray_Line_PlacesCopiesEvenlyBetweenStartAndEnd()
    {
        var doc = SceneDoc(
            ("Cube", Array.Empty<(string, string)>()),
            ("PathArray", new[]
            {
                ("Mode", "Line"), ("Count", "5"),
                ("StartX", "0"), ("StartY", "1"), ("StartZ", "0"),
                ("EndX", "4"), ("EndY", "1"), ("EndZ", "-2")
            }));
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(5, result.Items.Count);
        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(i * 1f, result.Items[i].Position.X, 3);
            Assert.Equal(1f, result.Items[i].Position.Y, 3);
            Assert.Equal(-i * 0.5f, result.Items[i].Position.Z, 3);
        }
    }

    [Fact]
    public void PathArray_Helix_FollowsRadiusTurnsAndRise()
    {
        var doc = SceneDoc(
            ("Cube", Array.Empty<(string, string)>()),
            ("PathArray", new[]
            {
                ("Mode", "Helix"), ("Count", "9"), ("Radius", "2"), ("Turns", "1"), ("Rise", "4"), ("StartAngle", "0")
            }));
        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(9, result.Items.Count);
        for (int i = 0; i < 9; i++)
        {
            var p = result.Items[i].Position;
            Assert.Equal(4f, p.X * p.X + p.Z * p.Z, 2);
            Assert.Equal(i * 0.5f, p.Y, 3);
        }
        Assert.Equal(2f, result.Items[0].Position.X, 3);
        Assert.Equal(-2f, result.Items[4].Position.X, 3);
    }

    [Fact]
    public void Instance_ReplacesMarkersWithPrototypeCopies()
    {
        var doc = new GraphDocument();
        var marker = AddNode(doc, "Cube", 0, 0, ("Size", "0.1"));
        var markerMove = AddNode(doc, "Transform", 80, 0, ("X", "-1"));
        var markers = AddNode(doc, "LinearArray", 160, 0, ("Count", "3"), ("SpacingX", "1"), ("SpacingY", "0"), ("SpacingZ", "0"));
        var proto = AddNode(doc, "Sphere", 80, 120, ("Radius", "0.2"));
        var instance = AddNode(doc, "Instance", 320, 60);
        var output = AddNode(doc, NodeRegistry.SceneOutputType, 440, 60);
        Connect(doc, marker, "out", markerMove, "in");
        Connect(doc, markerMove, "out", markers, "in");
        Connect(doc, markers, "out", instance, "points");
        Connect(doc, proto, "out", instance, "prototype");
        Connect(doc, instance, "out", output, "a");

        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(3, result.Items.Count);
        Assert.Equal(new[] { "Sphere_0", "Sphere_1", "Sphere_2" }, result.Items.Select(i => i.Name).ToArray());
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(-1f + i, result.Items[i].Position.X, 3);
            var bounds = GraphGeometry.GetWorldBounds(result.Items[i]);
            Assert.Equal(0.4f, bounds.Size.X, 2); // sphere diameter, not the marker cube
        }
    }

    [Fact]
    public void SurfaceScatter_IsDeterministic_AndRespectsUpFacingSurfaces()
    {
        var doc = new GraphDocument();
        var plate = AddNode(doc, "Box", 0, 0, ("SizeX", "2"), ("SizeY", "0.1"), ("SizeZ", "2"), ("Bevel", "0"));
        var plateMove = AddNode(doc, "Transform", 100, 0, ("Y", "0.05"));
        var chip = AddNode(doc, "Cube", 0, 140, ("Size", "0.1"));
        var scatter = AddNode(doc, "SurfaceScatter", 240, 60,
            ("Count", "10"), ("Seed", "5"), ("Offset", "0.05"), ("MinNormalY", "0.5"), ("AlignToNormal", "true"), ("ScaleJitter", "0.2"));
        var output = AddNode(doc, NodeRegistry.SceneOutputType, 460, 60);
        Connect(doc, plate, "out", plateMove, "in");
        Connect(doc, plateMove, "out", scatter, "surface");
        Connect(doc, chip, "out", scatter, "prototype");
        Connect(doc, scatter, "out", output, "a");

        var first = Eval(doc);
        var second = Eval(doc);
        AssertNoErrors(first);
        Assert.Equal(10, first.Items.Count);
        for (int i = 0; i < 10; i++)
        {
            var item = first.Items[i];
            // Plate top is at Y = 0.1; offset 0.05 along +Y keeps every chip on the upper face.
            Assert.Equal(0.15f, item.Position.Y, 3);
            Assert.InRange(item.Position.X, -1f, 1f);
            Assert.InRange(item.Position.Z, -1f, 1f);
            Assert.Equal(first.Items[i].Position.X, second.Items[i].Position.X, 4);
            Assert.Equal(first.Items[i].Position.Z, second.Items[i].Position.Z, 4);
            Assert.InRange(item.Scale.X, 0.8f, 1.2f);
            // Local +Y maps to the plate normal (+Y).
            var up = Vector3D.Transform(Vector3D<float>.UnitY, item.Rotation);
            Assert.Equal(1f, up.Y, 3);
        }
        // Surface scatter keeps the prototype out of the result when no surface is connected.
        doc.Connections.RemoveAll(c => c.ToPort == "surface");
        Assert.Empty(Eval(doc).Items);
    }

    [Fact]
    public void SurfaceScatter_AlignsToTiltedSurfaceNormals()
    {
        var doc = new GraphDocument();
        var plate = AddNode(doc, "Box", 0, 0, ("SizeX", "2"), ("SizeY", "0.1"), ("SizeZ", "2"), ("Bevel", "0"));
        // Tilt 30° about X: the top face normal becomes (0, cos30, sin30) ≈ (0, 0.866, 0.5).
        // MinNormalY 0.7 keeps only that face (side faces have normal Y ≤ 0.5).
        var tilt = AddNode(doc, "Transform", 100, 0, ("RotX", "30"));
        var chip = AddNode(doc, "Cube", 0, 140, ("Size", "0.1"));
        var scatter = AddNode(doc, "SurfaceScatter", 240, 60,
            ("Count", "4"), ("Seed", "1"), ("Offset", "0.05"), ("MinNormalY", "0.7"), ("AlignToNormal", "true"), ("ScaleJitter", "0"));
        var output = AddNode(doc, NodeRegistry.SceneOutputType, 460, 60);
        Connect(doc, plate, "out", tilt, "in");
        Connect(doc, tilt, "out", scatter, "surface");
        Connect(doc, chip, "out", scatter, "prototype");
        Connect(doc, scatter, "out", output, "a");

        var result = Eval(doc);
        AssertNoErrors(result);
        Assert.Equal(4, result.Items.Count);
        foreach (var item in result.Items)
        {
            var up = Vector3D.Transform(Vector3D<float>.UnitY, item.Rotation);
            Assert.Equal(0f, up.X, 2);
            Assert.Equal(MathF.Cos(30f * MathF.PI / 180f), up.Y, 2);
            Assert.Equal(MathF.Sin(30f * MathF.PI / 180f), up.Z, 2);
        }
    }

    [Fact]
    public void GraphPresets_EvaluateWithoutErrors_AndProduceExpectedCounts()
    {
        var expected = new Dictionary<string, int>
        {
            ["inspection-line"] = 7,
            ["pallet-stack"] = 18,
            ["flange-bolts"] = 9,
            ["surface-scatter"] = 15,
            ["helix-steps"] = 18
        };
        Assert.Equal(expected.Count, GraphPresets.All.Count);
        foreach (var preset in GraphPresets.All)
        {
            Assert.Equal(NodeGraphKind.Scene, preset.Kind);
            var doc = preset.Build();
            Assert.NotEmpty(doc.Nodes);
            Assert.NotEmpty(doc.Groups);
            var result = Eval(doc);
            Assert.True(result.Errors.Count == 0, $"{preset.Id}: {string.Join("; ", result.Errors)}");
            Assert.Equal(expected[preset.Id], result.Items.Count);
            foreach (var item in result.Items)
            {
                var bounds = GraphGeometry.GetWorldBounds(item);
                Assert.True(bounds.Min.Y >= -0.02f, $"{preset.Id}: {item.Name} dips below the floor ({bounds.Min.Y:F3})");
            }
        }
    }

    [Fact]
    public void DocumentClone_CopiesGroupFrames()
    {
        var doc = GraphPresets.Find("inspection-line")!.Build();
        var clone = doc.Clone();
        Assert.Equal(doc.Groups.Count, clone.Groups.Count);
        clone.Groups[0].Title = "changed";
        clone.Groups[0].Width += 50;
        Assert.NotEqual("changed", doc.Groups[0].Title);
        Assert.NotEqual(clone.Groups[0].Width, doc.Groups[0].Width);
        Assert.NotSame(doc.Groups[0], clone.Groups[0]);
    }
}
