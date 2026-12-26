using System;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class PlantSceneBuilderTests
{
    private static PlantLayout BuildSamplePlant()
    {
        var plant = PlantLayout.Create("Machining cell", "plant_demo");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");

        // Resolved dedicated machining model (builtin:equip/cnc-vmc850), 2400 mm high, with clearance.
        var resolvedModel = plant.AddStation(line.Id, "eq.cnc.vmc850@1.2.0", "VMC 850 #1", "st_10");
        resolvedModel.Transform = StationTransform.At(1200, 0, 4800, rotY: 90);
        resolvedModel.Footprint = StationFootprint.Create(2400, 2200, 1000);

        // Resolved builtin model (inspection-line stand-in), 850 mm high, raised 500 mm, no clearance.
        var resolved = plant.AddStation(line.Id, "eq.conveyor.belt@1.0.0", "Belt conveyor", "st_20");
        resolved.Transform = StationTransform.At(-3000, 500, 1000);
        resolved.Footprint = StationFootprint.Create(3000, 900, 0);

        // Unknown model id: fallback height, unknown colour, blank name falls back to the id.
        var unknown = plant.AddStation(line.Id, "eq.custom.unknown@1.0.0", null, "st_30");
        unknown.Transform = StationTransform.At(0, 0, 0, rotY: 180);
        unknown.Footprint = StationFootprint.Create(1000, 500, 250);

        return plant;
    }

    private static void AssertVector(Vector3D<float> expected, Vector3D<float> actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    [Fact]
    public void BuildSpecs_NullOrEmptyPlant_ReturnsNoSpecs()
    {
        var library = EquipmentLibrary.LoadDefault();
        Assert.Empty(PlantSceneBuilder.BuildSpecs(null, library));
        Assert.Empty(PlantSceneBuilder.BuildSpecs(PlantLayout.Create("Empty"), library));
        Assert.Null(PlantSceneBuilder.BuildSceneObject(null, library));
        Assert.Null(PlantSceneBuilder.BuildSceneObject(PlantLayout.Create("Empty"), library));
    }

    [Fact]
    public void BuildSpecs_ProducesStationBodiesAndClearancePads_InMillimetresConvertedToMetres()
    {
        var library = EquipmentLibrary.LoadDefault();
        var specs = PlantSceneBuilder.BuildSpecs(BuildSamplePlant(), library);

        Assert.Equal(5, specs.Count);
        Assert.Equal(
            new[] { PlantSceneSpecKind.ClearancePad, PlantSceneSpecKind.StationBody, PlantSceneSpecKind.StationBody, PlantSceneSpecKind.ClearancePad, PlantSceneSpecKind.StationBody },
            specs.Select(s => s.Kind).ToArray());
        Assert.Equal(new[] { "st_10", "st_10", "st_20", "st_30", "st_30" }, specs.Select(s => s.StationId).ToArray());
        Assert.All(specs, s =>
        {
            Assert.Equal("zone_1", s.ZoneId);
            Assert.Equal("line_1", s.LineId);
        });

        // --- st_10: resolved VMC850, 2400×2200 footprint, 1000 clearance, 2400 high, rotY 90 at (1200, 0, 4800) mm
        var pad = specs[0];
        Assert.Equal("Clearance st_10", pad.Name);
        Assert.Equal("eq.cnc.vmc850@1.2.0", pad.ModelId);
        AssertVector(new Vector3D<float>(1.2f, 0.01f, 4.8f), pad.Position);
        AssertVector(new Vector3D<float>(4.4f, 0.02f, 4.2f), pad.Size);// (2400 + 2×1000) × 20 × (2200 + 2×1000) mm
        Assert.Equal(90f, pad.RotationYDegrees);
        Assert.Equal(PlantSceneBuilder.ClearancePadColor, pad.Color);
        Assert.False(pad.IsPlaceholder);
        Assert.True(pad.IsResolved);
        Assert.False(pad.IsUnknown);

        var vmc = specs[1];
        Assert.Equal("VMC 850 #1 [st_10]", vmc.Name);
        Assert.Equal("eq.cnc.vmc850@1.2.0", vmc.ModelId);
        AssertVector(new Vector3D<float>(1.2f, 1.2f, 4.8f), vmc.Position);// base 0 + height 2400/2 → 1.2 m
        AssertVector(new Vector3D<float>(2.4f, 2.4f, 2.2f), vmc.Size);
        Assert.Equal(90f, vmc.RotationYDegrees);
        Assert.Equal(PlantSceneBuilder.ResolvedColor, vmc.Color);
        Assert.False(vmc.IsPlaceholder);
        Assert.True(vmc.IsResolved);
        Assert.Equal("machining", vmc.Category);

        // --- st_20: resolved belt conveyor, no clearance → body only, raised 500 mm, 850 mm high
        var belt = specs[2];
        Assert.Equal("Belt conveyor [st_20]", belt.Name);
        Assert.Equal("eq.conveyor.belt@1.0.0", belt.ModelId);
        AssertVector(new Vector3D<float>(-3.0f, 0.925f, 1.0f), belt.Position);// (500 + 850/2) mm
        AssertVector(new Vector3D<float>(3.0f, 0.85f, 0.9f), belt.Size);
        Assert.Equal(0f, belt.RotationYDegrees);
        Assert.Equal(PlantSceneBuilder.ResolvedColor, belt.Color);
        Assert.False(belt.IsPlaceholder);

        // --- st_30: unknown model → red-ish placeholder, default 1800 mm height, blank name → id
        var unknownPad = specs[3];
        Assert.Equal("Clearance st_30", unknownPad.Name);
        AssertVector(new Vector3D<float>(0f, 0.01f, 0f), unknownPad.Position);
        AssertVector(new Vector3D<float>(1.5f, 0.02f, 1.0f), unknownPad.Size);// 1000+2×250 × 500+2×250 mm
        Assert.Equal(180f, unknownPad.RotationYDegrees);
        Assert.True(unknownPad.IsPlaceholder);

        var unknown = specs[4];
        Assert.Equal("st_30 [st_30]", unknown.Name);
        Assert.Equal("eq.custom.unknown@1.0.0", unknown.ModelId);
        AssertVector(new Vector3D<float>(0f, 0.9f, 0f), unknown.Position);// 1800/2 mm → 0.9 m
        AssertVector(new Vector3D<float>(1.0f, 1.8f, 0.5f), unknown.Size);
        Assert.Equal(180f, unknown.RotationYDegrees);
        Assert.Equal(PlantSceneBuilder.UnknownColor, unknown.Color);
        Assert.True(unknown.IsPlaceholder);
    }

    [Fact]
    public void BuildSpecs_WithoutLibrary_TreatsEveryStationAsUnknown()
    {
        var plant = BuildSamplePlant();
        var specs = PlantSceneBuilder.BuildSpecs(plant, library: null);
        Assert.Equal(5, specs.Count);
        var vmc = specs.Single(s => s.StationId == "st_10" && s.Kind == PlantSceneSpecKind.StationBody);
        Assert.Equal(PlantSceneBuilder.UnknownColor, vmc.Color);
        Assert.True(vmc.IsPlaceholder);
        Assert.InRange(vmc.Size.Y, 1.7999f, 1.8001f); // default height instead of the library's 2400 mm
    }

    [Fact]
    public void BuildSpecs_AppliesStationScale_ToSizesAndClearance()
    {
        var plant = PlantLayout.Create("Scaled", "plant_scaled");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        var station = plant.AddStation(line.Id, "eq.cnc.vmc850@1.2.0", "Scaled VMC", "st_10");
        station.Transform = StationTransform.At(1000, 200, 3000, rotY: 0, scale: 2f);
        station.Footprint = StationFootprint.Create(1000, 500, 100);
        var library = EquipmentLibrary.LoadDefault();

        var specs = PlantSceneBuilder.BuildSpecs(plant, library);
        var pad = specs[0];
        var body = specs[1];

        // width 1000×2 = 2000, clearance 100×2 = 200 → pad width 2000 + 2×200 = 2400 mm
        AssertVector(new Vector3D<float>(2.4f, 0.02f, 1.4f), pad.Size);
        AssertVector(new Vector3D<float>(1.0f, 0.21f, 3.0f), pad.Position);// (200 + 20/2) mm base elevation
        // height 2400×2 = 4800 mm, base 200 mm → centre (200 + 2400) mm = 2.6 m
        AssertVector(new Vector3D<float>(2.0f, 4.8f, 1.0f), body.Size);
        AssertVector(new Vector3D<float>(1.0f, 2.6f, 3.0f), body.Position);
    }

    [Fact]
    public void BuildSceneObject_CreatesTaggedAssemblyOfParametricBoxes()
    {
        var plant = BuildSamplePlant();
        var library = EquipmentLibrary.LoadDefault();
        var root = PlantSceneBuilder.BuildSceneObject(plant, library);

        Assert.NotNull(root);
        Assert.Equal("Machining cell · Layout", root!.Name);
        Assert.Null(root.SceneObject.MeshBlueprint); // assembly root has no mesh of its own
        Assert.True(PlantSceneBuilder.IsPlantVisualObject(root));
        Assert.Equal(5, root.Children.Count);
        Assert.Equal(
            new[] { "Clearance st_10", "VMC 850 #1 [st_10]", "Belt conveyor [st_20]", "Clearance st_30", "st_30 [st_30]" },
            root.Children.Select(c => c.Name).ToArray());
        Assert.All(root.Children, child => Assert.True(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(child)));

        // Clearance pad child: parametric box matching the spec, coloured by the spec colour.
        var pad = root.Children[0];
        Assert.NotNull(pad.SceneObject.MeshBlueprint);
        var padPrimitive = pad.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric");
        Assert.NotNull(padPrimitive);
        Assert.Equal(4.4f, padPrimitive!.SizeX, 3);
        Assert.Equal(0.02f, padPrimitive.SizeY, 3);
        Assert.Equal(4.2f, padPrimitive.SizeZ, 3);
        AssertVector(new Vector3D<float>(1.2f, 0.01f, 4.8f), pad.SceneObject.Transform.Position);
        Assert.Equal(PlantSceneBuilder.ClearancePadColor, pad.SceneObject.Material!.Albedo);

        // Resolved station body: legacy material carries the resolved colour and the legacy box is hidden by the nested mesh.
        var vmc = root.Children[1];
        Assert.Equal(PlantSceneBuilder.ResolvedColor, vmc.SceneObject.Material!.Albedo);
        Assert.False(vmc.SceneObject.Active);
        Assert.Equal(2.4f, vmc.SceneObject.GetCustomProperty<ParametricPrimitive>("Parametric")!.SizeX, 3);
        var rotatedX = Vector3D.Transform(Vector3D<float>.UnitX, vmc.SceneObject.Transform.Rotation);
        Assert.InRange(rotatedX.X, -0.001f, 0.001f);
        Assert.InRange(rotatedX.Z, -1.001f, -0.999f);
        Assert.NotEmpty(PlantEquipmentVisuals.FindParts(vmc));

        // Resolved station body: non-placeholder colour.
        var belt = root.Children[2];
        Assert.Equal(PlantSceneBuilder.ResolvedColor, belt.SceneObject.Material!.Albedo);

        // Custom root name is honoured.
        var renamed = PlantSceneBuilder.BuildSceneObject(plant, library, "My layout");
        Assert.Equal("My layout", renamed!.Name);
        Assert.True(PlantSceneBuilder.IsPlantVisualObject(renamed));
    }

    [Fact]
    public void IsPlantVisualObject_RecognisesGeneratedRootsAndDescendants_Only()
    {
        var root = PlantSceneBuilder.BuildSceneObject(BuildSamplePlant(), EquipmentLibrary.LoadDefault())!;
        var cube = SceneObjectViewModel.CreateCube("User cube");

        Assert.True(PlantSceneBuilder.IsPlantVisualObject(root));
        Assert.False(PlantSceneBuilder.IsPlantVisualObject(cube));
        Assert.False(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(cube));
        Assert.False(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(null));
        Assert.True(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(root.Children[1]));

        // The marker survives cloning (used by scene undo snapshots).
        var clone = root.Clone();
        Assert.True(PlantSceneBuilder.IsPlantVisualObject(clone));
        Assert.True(PlantSceneBuilder.IsPlantVisualObjectOrDescendant(clone.Children[0]));
    }

    [Fact]
    public void BuildSpecsAndScene_LegacyPlaceholderModel_StillUsesPlaceholderShellAndAmberColour()
    {
        var library = EquipmentLibrary.LoadDefault();
        library.Models.Add(EquipmentModelDefinition.Create("eq.legacy.lathe", "1.0.0", "Legacy lathe", "machining",
            "builtin:placeholder/cnc-lathe", 2600, 2000, 1800, 1000));
        var plant = PlantLayout.Create("Legacy", "plant_legacy");
        var zone = plant.AddZone("Hall", "zone_1");
        var line = plant.AddLine(zone.Id, "Line A", "line_1");
        var station = plant.AddStation(line.Id, "eq.legacy.lathe@1.0.0", "Legacy lathe", "st_10");
        station.Footprint = StationFootprint.Create(2600, 2000, 1000);

        var specs = PlantSceneBuilder.BuildSpecs(plant, library);
        Assert.Equal(2, specs.Count);
        Assert.All(specs, s => Assert.True(s.IsPlaceholder));
        var body = specs[1];
        Assert.Equal(PlantSceneBuilder.PlaceholderColor, body.Color);
        Assert.False(body.IsResolved);
        Assert.False(body.IsUnknown);
        Assert.Equal("machining", body.Category);

        var root = PlantSceneBuilder.BuildSceneObject(plant, library)!;
        var bodyVm = root.Children[1];
        Assert.Equal(PlantSceneBuilder.PlaceholderColor, bodyVm.SceneObject.Material!.Albedo);
        Assert.False(bodyVm.SceneObject.Active);
        var parts = PlantEquipmentVisuals.FindParts(bodyVm);
        Assert.Equal(new[] { "Plinth", "Cabinet", "CategoryBand", "Cap" }, parts.Select(p => p.Name).ToArray());
        Assert.Equal(EquipmentPalette.PlaceholderTint("machining"), parts[2].SceneObject.Material!.Albedo);
    }
}
