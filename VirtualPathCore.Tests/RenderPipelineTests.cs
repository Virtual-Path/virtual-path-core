using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class RenderPipelineTests
{
    // ---------- Shadow map math ----------

    [Fact]
    public void ShadowMapMath_ComputeBounds_IncludesChildrenAndSkipsInactive()
    {
        var scene = new SceneService();
        var root = scene.AddCube("Root");
        root.PositionX = 2f;
        var child = SceneObjectViewModel.CreateCube("Child");
        child.PositionX = 4f; // world 6 -> max X 6.5
        root.AddChildViewModel(child);
        scene.SubscribeTo(root);
        var hidden = scene.AddCube("Hidden");
        hidden.PositionX = 100f;
        hidden.IsVisible = false;

        var bounds = ShadowMapMath.ComputeBounds(scene.SceneObjects.Select(v => v.SceneObject));

        Assert.NotNull(bounds);
        Assert.InRange(bounds!.Value.Min.X, 1.49f, 1.51f);
        Assert.InRange(bounds.Value.Max.X, 6.49f, 6.51f);
        Assert.True(bounds.Value.Max.X < 10f);
        Assert.Null(ShadowMapMath.ComputeBounds(Array.Empty<SceneObject>()));
    }

    [Fact]
    public void ShadowMapMath_LightMatrix_FitsWholeSceneIntoClipVolume()
    {
        var bounds = new Bounds3(new Vector3D<float>(-2f, 0f, -1f), new Vector3D<float>(3f, 4f, 2f));
        var direction = ShadowMapMath.DefaultDirection;
        var matrix = ShadowMapMath.BuildLightViewProjection(bounds, direction, out var lightPosition);

        var center = (bounds.Min + bounds.Max) * 0.5f;
        Assert.True(lightPosition.Y > bounds.Max.Y);
        Assert.True(Vector3D.Dot(lightPosition - center, direction) < 0f, "light must sit on the source side of its travel direction");

        foreach (var corner in Corners(bounds))
        {
            var clip = TransformRowVector(corner, matrix);
            Assert.True(clip.W > 0f);
            float x = clip.X / clip.W;
            float y = clip.Y / clip.W;
            float z = clip.Z / clip.W;
            Assert.InRange(x, -1.001f, 1.001f);
            Assert.InRange(y, -1.001f, 1.001f);
            Assert.InRange(z, -1.001f, 1.001f);
        }
    }

    [Fact]
    public void ShadowMapMath_DefaultDirection_IsNormalisedAndFallsBackSafely()
    {
        Assert.Equal(1f, ShadowMapMath.DefaultDirection.Length, 4);
        var bounds = new Bounds3(Vector3D<float>.Zero, new Vector3D<float>(1f, 1f, 1f));
        var matrix = ShadowMapMath.BuildLightViewProjection(bounds, Vector3D<float>.Zero, out var lightPosition);
        Assert.True(float.IsFinite(lightPosition.X) && float.IsFinite(lightPosition.Y) && float.IsFinite(lightPosition.Z));
        Assert.True(matrix.M44 != 0f || matrix.M34 != 0f);
    }

    // ---------- Batching / material pipeline ----------

    [Fact]
    public void MeshBatcher_SeparatesObjectsWithDifferentDetailOrEmissive()
    {
        var scene = new SceneService();
        scene.AddCube("A");
        scene.AddCube("B");
        var floor = scene.AddCube("Floor");
        floor.SceneObject.Material!.Detail = SurfaceDetail.EpoxyFloor;
        floor.SceneObject.Material.DetailScale = 1f;
        var lamp = scene.AddCube("Lamp");
        lamp.SceneObject.Material!.Emissive = new Vector3D<float>(1f, 0.9f, 0.7f);
        lamp.SceneObject.Material.EmissiveIntensity = 4f;

        var plan = MeshBatcher.BuildPlan(scene.SceneObjects.Select(v => v.SceneObject));

        Assert.Equal(3, plan.Batches.Count);
        var plain = plan.Batches.Single(b => b.Material.Detail == SurfaceDetail.None && b.Material.EmissiveIntensity == 0f);
        Assert.Equal(2, plain.SourceObjects);
        var floorBatch = plan.Batches.Single(b => b.Material.Detail == SurfaceDetail.EpoxyFloor);
        Assert.Equal(1, floorBatch.SourceObjects);
        var lampBatch = plan.Batches.Single(b => b.Material.EmissiveIntensity == 4f);
        Assert.Equal(1, lampBatch.SourceObjects);
    }

    [Fact]
    public void MaterialClone_CopiesDetailAndEmissive()
    {
        var material = new Material
        {
            Name = "Steel",
            Detail = SurfaceDetail.BrushedMetal,
            DetailScale = 2.5f,
            Emissive = new Vector3D<float>(1f, 0.5f, 0.25f),
            EmissiveIntensity = 3f
        };
        var clone = material.Clone();
        Assert.Equal(SurfaceDetail.BrushedMetal, clone.Detail);
        Assert.Equal(2.5f, clone.DetailScale, 3);
        Assert.Equal(3f, clone.EmissiveIntensity, 3);
        Assert.Equal(new Vector3D<float>(1f, 0.5f, 0.25f), clone.Emissive);
    }

    [Fact]
    public void ProjectService_RoundTripsMaterialDetailAndEmissive()
    {
        var scene = new SceneService();
        var cube = scene.AddCube("RenderMat");
        var material = cube.SceneObject.Material!;
        material.Detail = SurfaceDetail.BrushedMetal;
        material.DetailScale = 2.5f;
        material.Emissive = new Vector3D<float>(1f, 0.5f, 0.25f);
        material.EmissiveIntensity = 3.25f;

        string path = Path.Combine(Path.GetTempPath(), $"vp-render-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects);
            var loaded = ProjectService.Load(path);
            var restored = loaded[0].SceneObject.Material!;
            Assert.Equal(SurfaceDetail.BrushedMetal, restored.Detail);
            Assert.Equal(2.5f, restored.DetailScale, 3);
            Assert.Equal(3.25f, restored.EmissiveIntensity, 3);
            Assert.Equal(1f, restored.Emissive.X, 3);
            Assert.Equal(0.5f, restored.Emissive.Y, 3);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ProjectService_RoundTripsGeneratedLightingRig()
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine });
        string path = Path.Combine(Path.GetTempPath(), $"vp-light-{Guid.NewGuid():N}.vpproj");
        try
        {
            ProjectService.Save(path, scene.SceneObjects.ToList(), null, "lit", null, null, null, scene.Scene.Lighting);
            var lighting = ProjectService.LoadSceneLighting(path);
            Assert.NotNull(lighting);
            Assert.NotNull(lighting!.DirectionalLight);
            Assert.True(lighting.DirectionalLight!.CastShadows);
            Assert.InRange(lighting.DirectionalLight.Intensity, 3f, 6f);
            Assert.InRange(lighting.DirectionalLight.ShadowStrength, 0.8f, 1f);
            Assert.Equal(scene.Scene.Lighting.DirectionalLight!.Direction.X, lighting.DirectionalLight.Direction.X, 3);
            Assert.Equal(2, lighting.PointLights.Count);
            Assert.All(lighting.PointLights, p => Assert.True(p.Intensity > 0f));
            Assert.Equal(scene.Scene.Lighting.Ambient.Intensity, lighting.Ambient.Intensity, 3);

            // Projects saved without lighting keep returning null (fallback lighting).
            ProjectService.Save(path, scene.SceneObjects.ToList(), null, "plain");
            Assert.Null(ProjectService.LoadSceneLighting(path));
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void ReplaceSceneCommand_RestoresLightingRigOnUndoAndRedo()
    {
        var scene = new SceneService();
        scene.AddCube("Before");
        var beforeLighting = new LightingData
        {
            Ambient = new AmbientLight { Intensity = 0.25f, Color = new Vector3D<float>(0.2f, 0.25f, 0.3f) },
            DirectionalLight = new DirectionalLight { Name = "OldKey", Direction = new Vector3D<float>(0.5f, -0.7f, 0.4f), Intensity = 2f }
        };
        var afterScene = new SceneService();
        IndustrialSceneGenerator.Build(afterScene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine });
        var afterLighting = afterScene.Scene.Lighting;

        var command = new VirtualPathCore.Services.UndoRedo.Commands.ReplaceSceneCommand(
            scene, "replace", scene.SceneObjects.ToList(), afterScene.SceneObjects.ToList(), null, beforeLighting, afterLighting);

        command.Execute();
        Assert.NotNull(scene.Scene.Lighting.DirectionalLight);
        Assert.True(scene.Scene.Lighting.DirectionalLight!.CastShadows);
        Assert.Equal(2, scene.Scene.Lighting.PointLights.Count);
        Assert.Equal(0.42f, scene.Scene.Lighting.Ambient.Intensity, 3);

        command.Undo();
        Assert.NotNull(scene.Scene.Lighting.DirectionalLight);
        Assert.Equal("OldKey", scene.Scene.Lighting.DirectionalLight!.Name);
        Assert.Empty(scene.Scene.Lighting.PointLights);
        Assert.Equal(0.25f, scene.Scene.Lighting.Ambient.Intensity, 3);
        Assert.Single(scene.SceneObjects);
    }

    [Fact]
    public void SceneService_Clear_ResetsLightingRigToDefaults()
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine });
        scene.Clear();
        Assert.Null(scene.Scene.Lighting.DirectionalLight);
        Assert.Empty(scene.Scene.Lighting.PointLights);
        Assert.Equal(1f, scene.Scene.Lighting.Ambient.Intensity, 3);
    }

    // ---------- Graphics quality presets ----------

    [Fact]
    public void GraphicsQuality_Presets_MapToExpectedValues_AndDetectCustom()
    {
        var high = GraphicsQuality.ForPreset("High");
        Assert.Equal(1f, high.RenderScale, 3);
        Assert.Equal(4, high.MsaaSamples);
        Assert.Equal("Medium", high.ShadowQuality);
        Assert.True(high.PostProcessing);
        Assert.True(high.ProceduralDetail);
        Assert.Equal("High", GraphicsQuality.DetectPreset(high.RenderScale, high.MsaaSamples, high.ShadowQuality, high.PostProcessing, high.ProceduralDetail));

        var performance = GraphicsQuality.ForPreset("Performance");
        Assert.Equal(0.65f, performance.RenderScale, 3);
        Assert.Equal(1, performance.MsaaSamples);
        Assert.Equal("Off", performance.ShadowQuality);
        Assert.False(performance.PostProcessing);
        Assert.False(performance.ProceduralDetail);

        var ultra = GraphicsQuality.ForPreset("Ultra");
        Assert.Equal(8, ultra.MsaaSamples);
        Assert.Equal("High", ultra.ShadowQuality);
        Assert.Equal(2048, GraphicsQuality.ShadowMapSizeFor(ultra.ShadowQuality));

        Assert.Equal("Custom", GraphicsQuality.DetectPreset(0.9f, 4, "Medium", true, true));
        Assert.Equal("Custom", GraphicsQuality.DetectPreset(high.RenderScale, high.MsaaSamples, high.ShadowQuality, true, false));
        Assert.Equal(512, GraphicsQuality.ShadowMapSizeFor("Low"));
        Assert.Equal(0, GraphicsQuality.ShadowMapSizeFor("Off"));
        Assert.Equal("Medium", GraphicsQuality.NormalizeShadowQuality("bogus"));
        Assert.Equal("High", GraphicsQuality.NormalizePreset("bogus"));
        Assert.Equal("100%", GraphicsQuality.RenderScaleLabel(1f));
        Assert.Equal("65%", GraphicsQuality.RenderScaleLabel(0.65f));
    }

    [Fact]
    public void RenderQualityState_FromSettings_ResolvesShadowAndDetailFlags()
    {
        var state = RenderQualityState.FromSettings(false, false, 0.65f, "Off");
        Assert.False(state.ShadowsEnabled);
        Assert.Equal(0, state.ShadowMapSize);
        Assert.False(state.ProceduralDetail);
        Assert.False(state.PostProcessingEnabled);
        Assert.Equal(0.65f, state.RenderScale, 3);

        var clamped = RenderQualityState.FromSettings(true, true, 9f, "High");
        Assert.True(clamped.ShadowsEnabled);
        Assert.Equal(2048, clamped.ShadowMapSize);
        Assert.Equal(GraphicsQuality.MaxRenderScale, clamped.RenderScale, 3);
    }

    [Fact]
    public void AppSettings_GraphicsDefaults_MatchHighPreset()
    {
        var settings = new AppSettings();
        Assert.Equal(1f, settings.RenderScale, 3);
        Assert.Equal("Medium", settings.ShadowQuality);
        Assert.True(settings.PostProcessing);
        Assert.True(settings.ProceduralDetail);
        Assert.Equal("High", settings.GraphicsPreset);
        Assert.Equal("High", GraphicsQuality.DetectPreset(settings.RenderScale, settings.MsaaSamples,
            settings.ShadowQuality, settings.PostProcessing, settings.ProceduralDetail));
    }

    // ---------- Industrial scene lighting / palette ----------

    [Theory]
    [InlineData(IndustrialSceneType.InspectionLine)]
    [InlineData(IndustrialSceneType.BinPicking)]
    [InlineData(IndustrialSceneType.Palletizing)]
    [InlineData(IndustrialSceneType.Assembly)]
    [InlineData(IndustrialSceneType.Measurement)]
    [InlineData(IndustrialSceneType.SurfaceDefect)]
    public void IndustrialSceneGenerator_AppliesShadowedLightingRigAndProceduralMaterials(IndustrialSceneType type)
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions
        {
            SceneType = type,
            Seed = 42,
            WorkpieceCount = 8,
            IncludeDefects = true
        });

        var lighting = scene.Scene.Lighting;
        Assert.NotNull(lighting.DirectionalLight);
        Assert.True(lighting.DirectionalLight!.Enabled);
        Assert.True(lighting.DirectionalLight.CastShadows);
        Assert.InRange(lighting.DirectionalLight.Intensity, 3f, 6f);
        Assert.InRange(lighting.DirectionalLight.ShadowStrength, 0.8f, 1f);
        Assert.Equal(1f, lighting.DirectionalLight.Direction.Length, 3);
        Assert.Equal(2, lighting.PointLights.Count);
        Assert.All(lighting.PointLights, p => Assert.True(p.Enabled && p.Intensity > 0f));
        Assert.True(lighting.Ambient.Intensity > 0.2f);

        var all = Flatten(scene.SceneObjects).ToList();
        var floor = all.Single(o => o.Name == "Factory_Floor");
        Assert.Equal(SurfaceDetail.EpoxyFloor, floor.SceneObject.Material!.Detail);
        Assert.Contains(all, o => o.SceneObject.Material!.Detail != SurfaceDetail.None);
        var wall = all.Single(o => o.Name == "Factory_Wall");
        Assert.Equal(SurfaceDetail.Concrete, wall.SceneObject.Material!.Detail);
    }

    [Fact]
    public void IndustrialSceneGenerator_UsesEmissiveLampsAndWindowGlass()
    {
        var scene = new SceneService();
        IndustrialSceneGenerator.Build(scene, new IndustrialSceneOptions { SceneType = IndustrialSceneType.InspectionLine });
        var all = Flatten(scene.SceneObjects).ToList();

        var ringLight = all.Single(o => o.Name == "Inspection_RingLight_LED");
        Assert.True(ringLight.SceneObject.Material!.EmissiveIntensity >= 3f);
        var windows = all.Single(o => o.Name == "Wall_Windows");
        Assert.Equal(SurfaceDetail.WindowGlass, windows.SceneObject.Material!.Detail);
        var lens = all.Single(o => o.Name == "Inspection_LensGlass");
        Assert.True(lens.SceneObject.Material!.Roughness <= 0.1f);
    }

    // ---------- Shader contracts ----------

    [Fact]
    public void ShaderFiles_ImplementCookTorranceShadowsEnvironmentDetailAndBloom()
    {
        string pbr = ReadShader("PBR.frag");
        Assert.Contains("DistributionGGX", pbr);
        Assert.Contains("GeometrySmith", pbr);
        Assert.Contains("FresnelSchlick", pbr);
        Assert.Contains("ShadowFactor", pbr);
        Assert.Contains("uniform sampler2D ShadowMap", pbr);
        Assert.Contains("ACESFilm", pbr);
        Assert.Contains("EnvironmentSpecular", pbr);
        Assert.Contains("EnvironmentDiffuse", pbr);
        Assert.Contains("ApplyDetail", pbr);
        Assert.Contains("uniform int Detail", pbr);
        Assert.Contains("uniform vec3 Emissive", pbr);

        string shadowFrag = ReadShader("Shadow.frag");
        Assert.Contains("PackDepth", shadowFrag);
        string shadowVert = ReadShader("Shadow.vert");
        Assert.Contains("ObjectToClip", shadowVert);

        string postFrag = ReadShader("Post.frag");
        Assert.Contains("BrightPass", postFrag);
        Assert.Contains("Blur9", postFrag);
        Assert.Contains("BloomTex", postFrag);
        Assert.Contains("VignetteStrength", postFrag);
        string postVert = ReadShader("Post.vert");
        Assert.Contains("In_Position", postVert);
    }

    // ---------- helpers ----------

    private static IEnumerable<SceneObjectViewModel> Flatten(IEnumerable<SceneObjectViewModel> roots)
    {
        foreach (var vm in roots)
        {
            yield return vm;
            foreach (var child in Flatten(vm.Children))
                yield return child;
        }
    }

    private static IEnumerable<Vector3D<float>> Corners(Bounds3 b)
    {
        for (int i = 0; i < 8; i++)
        {
            yield return new Vector3D<float>(
                (i & 1) == 0 ? b.Min.X : b.Max.X,
                (i & 2) == 0 ? b.Min.Y : b.Max.Y,
                (i & 4) == 0 ? b.Min.Z : b.Max.Z);
        }
    }

    private static Vector4D<float> TransformRowVector(Vector3D<float> p, Matrix4X4<float> m)
    {
        float x = p.X * m.M11 + p.Y * m.M21 + p.Z * m.M31 + m.M41;
        float y = p.X * m.M12 + p.Y * m.M22 + p.Z * m.M32 + m.M42;
        float z = p.X * m.M13 + p.Y * m.M23 + p.Z * m.M33 + m.M43;
        float w = p.X * m.M14 + p.Y * m.M24 + p.Z * m.M34 + m.M44;
        return new Vector4D<float>(x, y, z, w);
    }

    private static string ReadShader(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Resources", "Shaders", fileName);
        Assert.True(File.Exists(path), $"shader not copied to test output: {path}");
        return File.ReadAllText(path);
    }
}
