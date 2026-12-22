using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>A ready-made industrial part (single parametric body or a small multi-mesh assembly).</summary>
public sealed record PartDefinition(string Id, string TitleKey, string CategoryKey, Func<SceneObjectViewModel> Build);

/// <summary>
/// Built-in parts library: common industrial / logistics components built procedurally so they
/// stay dependency-free and rest on the floor (Y = 0) when inserted at the origin.
/// </summary>
public static class PartsLibrary
{
    public static IReadOnlyList<PartDefinition> All { get; } = new[]
    {
        new PartDefinition("pallet", "PartPallet", "PartCatLogistics", BuildPallet),
        new PartDefinition("carton", "PartCarton", "PartCatLogistics", BuildCarton),
        new PartDefinition("bolt", "PartBolt", "PartCatFasteners", BuildBolt),
        new PartDefinition("flange", "PartFlange", "PartCatFasteners", BuildFlange),
        new PartDefinition("bracket", "PartBracket", "PartCatStructure", BuildBracket),
        new PartDefinition("sensor-post", "PartSensorPost", "PartCatStructure", BuildSensorPost),
        new PartDefinition("gear", "PartGear", "PartCatMotion", BuildGear),
        new PartDefinition("roller", "PartRoller", "PartCatMotion", BuildRoller)
    };

    public static PartDefinition? Find(string? id) => id == null ? null : All.FirstOrDefault(p => p.Id == id);

    // ---------- builders ----------

    private static SceneObjectViewModel BuildPallet()
    {
        var wood = Material("Wood", 0.66f, 0.50f, 0.31f, 0f, 0.86f);
        var children = new List<SceneObject>();
        // three bottom runners (1.0 × 0.10 × 0.10)
        var runner = BoxMesh(1.0f, 0.10f, 0.10f, 0.008f);
        foreach (float z in new[] { -0.35f, 0f, 0.35f })
            children.Add(Part("Runner", runner, wood.Clone(), new Vector3D<float>(0f, 0.05f, z)));
        // five deck boards (1.0 × 0.02 × 0.10) on top
        var board = BoxMesh(1.0f, 0.02f, 0.10f, 0.004f);
        foreach (float z in new[] { -0.36f, -0.18f, 0f, 0.18f, 0.36f })
            children.Add(Part("Board", board, wood.Clone(), new Vector3D<float>(0f, 0.11f, z)));
        return Assembly("Pallet", children);
    }

    private static SceneObjectViewModel BuildCarton()
    {
        var vm = SceneObjectViewModel.CreateParametric("Carton", ParametricPrimitive.CreateBox(0.4f, 0.3f, 0.3f, 0.006f));
        var material = vm.SceneObject.Material;
        if (material != null)
        {
            material.Name = "Carton";
            material.Albedo = new Vector4D<float>(0.72f, 0.55f, 0.34f, 1f);
            material.Metallic = 0f;
            material.Roughness = 0.85f;
        }
        // Rest on the floor when inserted at the origin.
        vm.SceneObject.Transform.Position = new Vector3D<float>(0f, 0.15f, 0f);
        return vm;
    }

    private static SceneObjectViewModel BuildBolt()
    {
        var steel = Material("Steel", 0.62f, 0.65f, 0.70f, 0.85f, 0.3f);
        var shaft = CylinderMesh(0.018f, 0.10f, 16, 0.002f);
        var head = PrismMesh(6, 0.032f, 0.022f);
        return Assembly("Bolt", new[]
        {
            Part("Shaft", shaft, steel, new Vector3D<float>(0f, 0.05f, 0f)),
            Part("Head", head, steel.Clone(), new Vector3D<float>(0f, 0.111f, 0f))
        });
    }

    private static SceneObjectViewModel BuildFlange()
    {
        var steel = Material("Steel", 0.58f, 0.61f, 0.66f, 0.8f, 0.35f);
        return Assembly("Flange", new[]
        {
            Part("Plate", CylinderMesh(0.15f, 0.03f, 36, 0.004f), steel, new Vector3D<float>(0f, 0.015f, 0f)),
            Part("Hub", TubeMesh(0.065f, 0.04f, 0.045f, 32), steel.Clone(), new Vector3D<float>(0f, 0.0525f, 0f))
        });
    }

    private static SceneObjectViewModel BuildBracket()
    {
        var aluminum = Material("Aluminum", 0.78f, 0.80f, 0.83f, 0.75f, 0.3f);
        return Assembly("Bracket", new[]
        {
            Part("Base", BoxMesh(0.20f, 0.012f, 0.14f, 0.003f), aluminum, new Vector3D<float>(0f, 0.006f, 0f)),
            Part("Upright", BoxMesh(0.012f, 0.15f, 0.14f, 0.003f), aluminum.Clone(), new Vector3D<float>(-0.094f, 0.087f, 0f))
        });
    }

    private static SceneObjectViewModel BuildSensorPost()
    {
        var dark = Material("Post", 0.25f, 0.27f, 0.30f, 0.6f, 0.4f);
        var sensor = Material("Sensor", 0.08f, 0.10f, 0.14f, 0.3f, 0.3f);
        return Assembly("SensorPost", new[]
        {
            Part("BasePlate", BoxMesh(0.16f, 0.012f, 0.16f, 0.003f), dark, new Vector3D<float>(0f, 0.006f, 0f)),
            Part("Post", CylinderMesh(0.018f, 0.72f, 20, 0.003f), dark.Clone(), new Vector3D<float>(0f, 0.372f, 0f)),
            Part("SensorHead", BoxMesh(0.09f, 0.06f, 0.07f, 0.006f), sensor, new Vector3D<float>(0f, 0.762f, 0f))
        });
    }

    private static SceneObjectViewModel BuildGear()
    {
        var steel = Material("GearSteel", 0.45f, 0.48f, 0.52f, 0.8f, 0.35f);
        return Assembly("Gear", new[]
        {
            Part("Body", PrismMesh(16, 0.10f, 0.03f), steel, new Vector3D<float>(0f, 0.015f, 0f)),
            Part("Hub", CylinderMesh(0.035f, 0.05f, 20, 0.003f), steel.Clone(), new Vector3D<float>(0f, 0.025f, 0f))
        });
    }

    private static SceneObjectViewModel BuildRoller()
    {
        var aluminum = Material("Aluminum", 0.78f, 0.80f, 0.83f, 0.75f, 0.3f);
        var steel = Material("Shaft", 0.58f, 0.61f, 0.66f, 0.85f, 0.3f);
        return Assembly("Roller", new[]
        {
            Part("Sleeve", TubeMesh(0.045f, 0.032f, 0.50f, 28), aluminum, new Vector3D<float>(0f, 0.25f, 0f)),
            Part("Shaft", CylinderMesh(0.014f, 0.56f, 16, 0.002f), steel, new Vector3D<float>(0f, 0.28f, 0f))
        });
    }

    // ---------- helpers ----------

    private static Material Material(string name, float r, float g, float b, float metallic, float roughness)
        => new()
        {
            Name = name,
            Albedo = new Vector4D<float>(r, g, b, 1f),
            Metallic = metallic,
            Roughness = roughness
        };

    private static SceneObject Part(string name, MeshData mesh, Material material, Vector3D<float> position)
    {
        var obj = new SceneObject { Name = name, MeshBlueprint = mesh, Material = material };
        obj.Transform.Position = position;
        return obj;
    }

    private static SceneObjectViewModel Assembly(string name, IEnumerable<SceneObject> children)
    {
        var root = new SceneObject { Name = name };
        var vm = new SceneObjectViewModel(root);
        foreach (var child in children)
            vm.AddChildViewModel(new SceneObjectViewModel(child));
        return vm;
    }

    private static MeshData BoxMesh(float x, float y, float z, float bevel)
    {
        var builder = new MeshBuilder();
        builder.AddBox(Vector3D<float>.Zero, new Vector3D<float>(x, y, z), bevel);
        return builder.Build();
    }

    private static MeshData CylinderMesh(float radius, float height, int segments, float bevel)
    {
        var builder = new MeshBuilder();
        builder.AddCylinder(Vector3D<float>.Zero, radius, height, segments, bevel);
        return builder.Build();
    }

    private static MeshData TubeMesh(float outerRadius, float innerRadius, float height, int segments)
    {
        var builder = new MeshBuilder();
        builder.AddTube(Vector3D<float>.Zero, outerRadius, innerRadius, height, segments);
        return builder.Build();
    }

    private static MeshData PrismMesh(int sides, float circumRadius, float height)
    {
        var builder = new MeshBuilder();
        builder.AddPrismY(Vector3D<float>.Zero, sides, circumRadius, height);
        return builder.Build();
    }
}
