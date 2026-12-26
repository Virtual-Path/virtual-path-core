using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using Xunit.Abstractions;

namespace VirtualPathCore.Tests;

/// <summary>
/// Mesh resolution for plant / scenario equipment: every <c>builtin:</c> source prefix maps to real geometry,
/// placeholders keep an improved envelope shell, unknown models never throw, descriptors are cached by id +
/// version and simplified LOD descriptors differ by category.
/// </summary>
public class EquipmentMeshResolverTests
{
    private readonly ITestOutputHelper _output;

    public EquipmentMeshResolverTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private static void AssertVector(Vector3D<float> expected, Vector3D<float> actual, float tolerance = 1e-4f)
    {
        Assert.InRange(actual.X, expected.X - tolerance, expected.X + tolerance);
        Assert.InRange(actual.Y, expected.Y - tolerance, expected.Y + tolerance);
        Assert.InRange(actual.Z, expected.Z - tolerance, expected.Z + tolerance);
    }

    private static void AssertBoundsInsideEnvelope(EquipmentMeshDescriptor descriptor, float tolerance = 0.02f)
    {
        var env = descriptor.Envelope;
        float minX = float.MaxValue, minY = float.MaxValue, minZ = float.MaxValue;
        float maxX = float.MinValue, maxY = float.MinValue, maxZ = float.MinValue;
        foreach (var part in descriptor.Parts)
        {
            foreach (var v in part.Mesh.Vertices)
            {
                var p = v.Position * part.LocalScale + part.LocalPosition;
                minX = MathF.Min(minX, p.X); minY = MathF.Min(minY, p.Y); minZ = MathF.Min(minZ, p.Z);
                maxX = MathF.Max(maxX, p.X); maxY = MathF.Max(maxY, p.Y); maxZ = MathF.Max(maxZ, p.Z);
            }
        }
        Assert.True(minX >= -env.X * 0.5f - tolerance, $"minX {minX} outside envelope X {env.X}");
        Assert.True(maxX <= env.X * 0.5f + tolerance, $"maxX {maxX} outside envelope X {env.X}");
        Assert.True(minZ >= -env.Z * 0.5f - tolerance, $"minZ {minZ} outside envelope Z {env.Z}");
        Assert.True(maxZ <= env.Z * 0.5f + tolerance, $"maxZ {maxZ} outside envelope Z {env.Z}");
        Assert.True(minY >= -tolerance, $"minY {minY} below floor");
        Assert.True(maxY <= env.Y + tolerance, $"maxY {maxY} above envelope Y {env.Y}");
    }

    private static void AssertPartsValid(EquipmentMeshDescriptor descriptor)
    {
        Assert.NotEmpty(descriptor.Parts);
        Assert.True(descriptor.TriangleCount > 0);
        Assert.True(descriptor.VertexCount > 0);
        foreach (var part in descriptor.Parts)
        {
            Assert.NotNull(part.Mesh);
            Assert.True(part.Mesh.Vertices.Length > 0, $"{descriptor.ModelId}/{part.Name} has no vertices");
            Assert.True(part.Mesh.Indices.Length >= 3 && part.Mesh.Indices.Length % 3 == 0, $"{descriptor.ModelId}/{part.Name} indices invalid");
            Assert.All(part.Mesh.Vertices, v =>
            {
                Assert.True(float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Position.Z));
                float len = MathF.Sqrt(v.Normal.X * v.Normal.X + v.Normal.Y * v.Normal.Y + v.Normal.Z * v.Normal.Z);
                Assert.InRange(len, 0.9f, 1.1f);
            });
            Assert.All(part.Mesh.Indices, i => Assert.True(i < part.Mesh.Vertices.Length));
        }
    }

    private static readonly string[] DedicatedEquipModels =
    {
        "eq.sorter.delta@1.0.0",
        "eq.packer.carton@1.0.0",
        "eq.wrapper.stretch@1.0.0",
        "eq.cnc.lathe@2.1.0",
        "eq.cnc.vmc850@1.2.0",
        "eq.washer.ultrasonic@1.0.0",
        "eq.marker.laser@1.0.0"
    };

    [Fact]
    public void StarterLibrary_EveryModel_ResolvesToRealMesh_NeverPlaceholder()
    {
        var library = EquipmentLibrary.LoadDefault();
        var resolver = new PlantModelMeshResolver();

        Assert.Equal(11, library.Models.Count);
        int resolved = 0, dedicated = 0, placeholder = 0;
        foreach (var model in library.Models)
        {
            var descriptor = resolver.Resolve(model);
            _output.WriteLine($"{model.Id} [{model.Category}] {model.Source} -> {descriptor.Kind}, {descriptor.Parts.Count} parts, {descriptor.TriangleCount} tris | {descriptor.Summary}");

            Assert.Equal(model.Id, descriptor.ModelId);
            Assert.Equal(model.Version, descriptor.Version);
            Assert.Equal(model.Source, descriptor.Source);
            Assert.Equal(model.Category, descriptor.Category);
            Assert.Equal(EquipmentDetailLevel.Detailed, descriptor.Detail);
            AssertPartsValid(descriptor);
            Assert.True(descriptor.HideEnvelopeBox);
            AssertBoundsInsideEnvelope(descriptor);

            if (model.Source.StartsWith(BuiltinEquipmentSources.PlaceholderPrefix, StringComparison.Ordinal))
            {
                placeholder++;
                Assert.Equal(EquipmentMeshKind.Placeholder, descriptor.Kind);
                Assert.True(descriptor.IsPlaceholder);
            }
            else
            {
                resolved++;
                Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
                Assert.False(descriptor.IsPlaceholder);
                Assert.StartsWith(BuiltinEquipmentSources.Prefix, descriptor.Source);
            }

            if (DedicatedEquipModels.Contains(model.Id))
            {
                dedicated++;
                Assert.StartsWith(BuiltinEquipmentSources.EquipPrefix, model.Source);
                Assert.True(descriptor.Parts.Count > 4, $"{model.Id} has only {descriptor.Parts.Count} parts");
                Assert.Contains("Procedural equipment", descriptor.Summary);
                Assert.Contains(descriptor.Parts, p => p.Material.Name == "PlantMachineBody"
                                                       && p.Material.Albedo == EquipmentPalette.CategoryColor(model.Category));
            }
        }
        Assert.Equal(11, resolved);
        Assert.Equal(7, dedicated);
        Assert.Equal(0, placeholder);
        Assert.Equal(library.Models.Count, resolver.BuildCount);
        Assert.Equal(library.Models.Count, resolver.CacheCount);
    }

    [Fact]
    public void StarterEquipModels_BuildDedicatedMeshes_LargerThanPlaceholderShell_WithDistinctParts()
    {
        var library = EquipmentLibrary.LoadDefault();
        var resolver = new PlantModelMeshResolver();
        var partSignatures = new List<string>();
        var triangleCounts = new List<int>();

        foreach (string id in DedicatedEquipModels)
        {
            var model = library.Find(id)!;
            var descriptor = resolver.Resolve(model);
            Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
            Assert.False(descriptor.IsPlaceholder);
            Assert.StartsWith("builtin:equip/", descriptor.Source);
            Assert.Contains("Procedural equipment", descriptor.Summary);

            // Every model has multiple named parts with unique names inside the model.
            var names = descriptor.Parts.Select(p => p.Name).ToList();
            Assert.True(names.Count >= 7, $"{id} has only {names.Count} parts: {string.Join(", ", names)}");
            Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());
            foreach (var part in descriptor.Parts)
            {
                Assert.True(part.TriangleCount > 0, $"{id}/{part.Name} is empty");
                Assert.Equal(Vector3D<float>.Zero, part.LocalPosition);
                Assert.True(part.Mesh.Vertices.Length > 0);
            }

            // More triangles than the legacy bevelled placeholder shell fitted to the same envelope.
            var legacy = EquipmentModelDefinition.Create(
                $"eq.legacy.{model.BaseId[3..]}", model.Version, model.Name, model.Category,
                "builtin:placeholder/cnc-lathe", model.Footprint.Width, model.Footprint.Depth, model.Footprint.Height, model.Clearance);
            var shell = resolver.Resolve(legacy);
            Assert.Equal(EquipmentMeshKind.Placeholder, shell.Kind);
            Assert.Equal(new[] { "Plinth", "Cabinet", "CategoryBand", "Cap" }, shell.Parts.Select(p => p.Name).ToArray());
            Assert.True(descriptor.TriangleCount > shell.TriangleCount * 2,
                $"{id} has {descriptor.TriangleCount} tris vs placeholder shell {shell.TriangleCount}");
            Assert.True(descriptor.Parts.Count > shell.Parts.Count);
            Assert.True(descriptor.VertexCount > shell.VertexCount);

            // Stays inside the model envelope (x/z centred, base on the floor, height <= envelope height).
            AssertBoundsInsideEnvelope(descriptor, 0.005f);
            Assert.True(descriptor.Parts.Max(p => p.Mesh.Vertices.Max(v => v.Position.Y)) > descriptor.Envelope.Y * 0.75f,
                $"{id} does not make use of its height envelope");

            partSignatures.Add(string.Join("+", names));
            triangleCounts.Add(descriptor.TriangleCount);
        }

        // Each model has its own distinct set of parts and its own geometry.
        Assert.Equal(DedicatedEquipModels.Length, partSignatures.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(DedicatedEquipModels.Length, triangleCounts.Distinct().Count());
    }

    [Fact]
    public void BuiltinEquipSources_EveryRegisteredKind_ResolvesToRealMesh()
    {
        var resolver = new PlantModelMeshResolver();
        var kinds = BuiltinEquipmentSources.All.Where(s => s.Kind == BuiltinEquipmentSourceKind.Equipment).ToList();
        Assert.Equal(7, kinds.Count);
        foreach (var source in kinds)
        {
            Assert.False(source.IsPlaceholder);
            Assert.True(source.IsReal);
            Assert.False(BuiltinEquipmentSources.IsPlaceholder(source.Source));
            var model = EquipmentModelDefinition.Create($"eq.test.equip.{source.Target}", "1.0.0", source.Target, "machining",
                source.Source, 2200, 1800, 2000);
            var descriptor = resolver.Resolve(model);
            _output.WriteLine($"equip/{source.Target} -> {descriptor.Kind}, {descriptor.Parts.Count} parts, {descriptor.TriangleCount} tris | {descriptor.Summary}");
            Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
            Assert.False(descriptor.IsPlaceholder);
            AssertPartsValid(descriptor);
            AssertBoundsInsideEnvelope(descriptor, 0.005f);
            Assert.Contains("Procedural equipment", descriptor.Summary);
            Assert.Contains($"'{source.Target}'", descriptor.Summary);
        }
    }

    [Fact]
    public void BuiltinEquip_UnknownKind_FallsBackToPlaceholderShell()
    {
        var resolver = new PlantModelMeshResolver();
        var model = EquipmentModelDefinition.Create("eq.test.unknown-equip", "1.0.0", "Unknown equip", "cnc",
            "builtin:equip/not-a-machine", 1000, 800, 1200);
        var descriptor = resolver.Resolve(model);
        Assert.Equal(EquipmentMeshKind.Placeholder, descriptor.Kind);
        AssertPartsValid(descriptor);
        AssertBoundsInsideEnvelope(descriptor);
        Assert.Equal(new[] { "Plinth", "Cabinet", "CategoryBand", "Cap" }, descriptor.Parts.Select(p => p.Name).ToArray());
    }

    [Fact]
    public void LegacyPlaceholderSource_StillResolvesToPlaceholderShell_ForOldManifests()
    {
        var resolver = new PlantModelMeshResolver();
        var model = EquipmentModelDefinition.Create("eq.legacy.vmc850", "1.2.0", "Legacy VMC", "machining",
            "builtin:placeholder/cnc-vmc850", 2400, 2200, 2400, 1000);
        var descriptor = resolver.Resolve(model);
        Assert.Equal(EquipmentMeshKind.Placeholder, descriptor.Kind);
        Assert.True(descriptor.IsPlaceholder);
        Assert.Equal(new[] { "Plinth", "Cabinet", "CategoryBand", "Cap" }, descriptor.Parts.Select(p => p.Name).ToArray());
        AssertPartsValid(descriptor);
        AssertBoundsInsideEnvelope(descriptor);
    }

    [Fact]
    public void BuiltinPartSources_EveryPartsLibraryPart_ResolvesToRealMesh()
    {
        var resolver = new PlantModelMeshResolver();
        foreach (var part in PartsLibrary.All)
        {
            var category = part.Id == "roller" ? "conveyor" : "structure";
            var model = EquipmentModelDefinition.Create($"eq.test.{part.Id}", "1.0.0", part.Id, category,
                BuiltinEquipmentSources.GetPartSource(part.Id), 1200, 900, 800);
            var descriptor = resolver.Resolve(model);
            _output.WriteLine($"part/{part.Id} -> {descriptor.Kind}, {descriptor.Parts.Count} parts, {descriptor.TriangleCount} tris | {descriptor.Summary}");
            Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
            AssertPartsValid(descriptor);
            AssertBoundsInsideEnvelope(descriptor);
        }
    }

    [Fact]
    public void BuiltinPart_Roller_Conveyor_ProducesMultiRollerBedWithFrameAndShafts()
    {
        var library = EquipmentLibrary.LoadDefault();
        var model = library.Find("eq.conveyor.roller@1.0.0")!;
        var descriptor = PlantModelMeshResolver.Shared.Resolve(model);

        Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
        Assert.Equal(new[] { "Rollers", "RollerShafts" }, descriptor.Parts.Select(p => p.Name).ToArray());
        AssertVector(new Vector3D<float>(3.0f, 0.8f, 1.0f), descriptor.Envelope);

        // The roller sleeve + frame are merged into one aluminium part, the shafts into one steel part.
        var rollers = descriptor.Parts[0];
        var shafts = descriptor.Parts[1];
        Assert.Equal("Aluminum", rollers.Material.Name);
        Assert.Equal("Shaft", shafts.Material.Name);
        Assert.True(rollers.TriangleCount > shafts.TriangleCount);
        // A single PartsLibrary roller is ~176 triangles (28-seg sleeve + 16-seg shaft); a 3 m bed with ~21 rollers
        // plus frame / legs / feet must be substantially more than one roller.
        Assert.True(rollers.TriangleCount > 4000, $"rollers part has only {rollers.TriangleCount} triangles");
        Assert.True(shafts.TriangleCount > 800, $"shafts part has only {shafts.TriangleCount} triangles");
        Assert.InRange(rollers.TriangleCount + shafts.TriangleCount, 5000, 20000);
        AssertBoundsInsideEnvelope(descriptor, 0.03f);
    }

    [Fact]
    public void BuiltinPart_UnknownPart_FallsBackToPlaceholder_NeverThrows()
    {
        var resolver = new PlantModelMeshResolver();
        var model = EquipmentModelDefinition.Create("eq.test.missing", "1.0.0", "Missing part", "conveyor",
            "builtin:part/does-not-exist", 1000, 800, 1200);
        var descriptor = resolver.Resolve(model);
        Assert.Equal(EquipmentMeshKind.Placeholder, descriptor.Kind);
        AssertPartsValid(descriptor);
        AssertBoundsInsideEnvelope(descriptor);
    }

    [Fact]
    public void BuiltinSceneSources_EveryIndustrialScene_ResolvesToCompositeMesh()
    {
        var resolver = new PlantModelMeshResolver();
        foreach (var sceneType in Enum.GetValues<IndustrialSceneType>())
        {
            string sceneId = BuiltinEquipmentSources.GetSceneId(sceneType);
            var model = EquipmentModelDefinition.Create($"eq.test.scene.{sceneId}", "1.0.0", sceneId, "inspection",
                BuiltinEquipmentSources.GetSceneSource(sceneType), 2000, 1500, 1800);
            var descriptor = resolver.Resolve(model);
            _output.WriteLine($"scene/{sceneId} -> {descriptor.Kind}, {descriptor.Parts.Count} parts, {descriptor.TriangleCount} tris | {descriptor.Summary}");
            Assert.Equal(EquipmentMeshKind.Resolved, descriptor.Kind);
            AssertPartsValid(descriptor);
            AssertBoundsInsideEnvelope(descriptor);
            Assert.Contains("IndustrialSceneGenerator", descriptor.Summary);
        }
    }

    [Fact]
    public void BuiltinScene_InspectionLine_PicksConveyorOrVisionParts_ByCategory()
    {
        var library = EquipmentLibrary.LoadDefault();
        var resolver = new PlantModelMeshResolver();
        var conveyor = resolver.Resolve(library.Find("eq.conveyor.belt@1.0.0")!);
        var vision = resolver.Resolve(library.Find("eq.vision.station@1.0.0")!);
        var robot = resolver.Resolve(library.Find("eq.robot.palletizer@1.2.0")!);

        _output.WriteLine($"conveyor.belt: {conveyor.TriangleCount} tris / {conveyor.Parts.Count} parts: {string.Join(", ", conveyor.Parts.Select(p => p.Name))}");
        _output.WriteLine($"vision.station: {vision.TriangleCount} tris / {vision.Parts.Count} parts: {string.Join(", ", vision.Parts.Select(p => p.Name))}");
        _output.WriteLine($"robot.palletizer: {robot.TriangleCount} tris / {robot.Parts.Count} parts: {string.Join(", ", robot.Parts.Select(p => p.Name))}");

        Assert.Contains("Conveyor_Frame", conveyor.Summary);
        Assert.Contains("Conveyor_Belt", conveyor.Summary);
        Assert.DoesNotContain("Gantry", conveyor.Summary);

        Assert.Contains("Gantry_Frame", vision.Summary);
        Assert.Contains("Inspection_Camera", vision.Summary);
        Assert.DoesNotContain("Conveyor_", vision.Summary);

        Assert.Contains("Robot_Arm", robot.Summary);
        Assert.Contains("Pallet_Base", robot.Summary);
        Assert.DoesNotContain("Infeed_Conveyor", robot.Summary);

        // Materials come from the generated scene palette: rubber belt / safety guides for the conveyor,
        // an emissive ring-light LED and lens glass for the vision gate.
        Assert.Contains(conveyor.Parts, p => p.Material.Detail == SurfaceDetail.Rubber && p.Material.Albedo.X < 0.2f);
        Assert.Contains(vision.Parts, p => p.Material.EmissiveIntensity > 0f);
        Assert.NotEqual(EquipmentPalette.CategoryColor("conveyor"), EquipmentPalette.CategoryColor("inspection"));
        Assert.NotEqual(string.Join(",", conveyor.Parts.Select(p => p.Name)), string.Join(",", vision.Parts.Select(p => p.Name)));
    }

    [Fact]
    public void UnknownModel_ReturnsPlainUnknownDescriptor_WithoutParts()
    {
        var resolver = new PlantModelMeshResolver();
        var descriptor = resolver.Resolve("eq.custom.mystery@9.9.9", EquipmentLibrary.LoadDefault());
        Assert.Equal(EquipmentMeshKind.Unknown, descriptor.Kind);
        Assert.True(descriptor.IsPlaceholder);
        Assert.Empty(descriptor.Parts);
        Assert.Equal(0, descriptor.TriangleCount);
        Assert.False(descriptor.HideEnvelopeBox);
        AssertVector(new Vector3D<float>(1f, PlantSceneBuilder.DefaultHeightMm / 1000f, 1f), descriptor.Envelope);

        // Null model and null id are also safe.
        var nullModel = resolver.Resolve((EquipmentModelDefinition?)null);
        Assert.Equal(EquipmentMeshKind.Unknown, nullModel.Kind);
        Assert.Equal(nullModel, resolver.Resolve((EquipmentModelDefinition?)null)); // cached
    }

    [Fact]
    public void BrokenOrUnsupportedSource_FallsBackToPlaceholder_AndBrokenGeneratorIsCaught()
    {
        var resolver = new PlantModelMeshResolver();
        foreach (string source in new[] { "builtin:scene/not-a-scene", "builtin:part/", "models/custom.glb", "builtin:weird/x", "" })
        {
            var model = EquipmentModelDefinition.Create("eq.test.bad-source", "1.0.0", "Bad", "cnc", source, 1000, 1000, 1500);
            var descriptor = resolver.Resolve(model);
            Assert.True(descriptor.Kind is EquipmentMeshKind.Placeholder, $"source '{source}' -> {descriptor.Kind}");
            AssertPartsValid(descriptor);
            AssertBoundsInsideEnvelope(descriptor);
        }

        // A generator that throws is converted into the placeholder fallback descriptor (no exception escapes).
        var fallback = EquipmentMeshFactory.BuildFallback(
            EquipmentModelDefinition.Create("eq.test.boom", "1.0.0", "Boom", "cnc", "builtin:scene/inspection-line", 1000, 1000, 1000),
            "eq.test.boom@1.0.0", EquipmentDetailLevel.Detailed, "key");
        Assert.Equal(EquipmentMeshKind.Placeholder, fallback.Kind);
        AssertPartsValid(fallback);
    }

    [Fact]
    public void Cache_IsKeyedByModelIdAndVersion_AndSharesDescriptors()
    {
        var resolver = new PlantModelMeshResolver();
        var v1 = EquipmentModelDefinition.Create("eq.cache.test", "1.0.0", "Cache", "conveyor", "builtin:part/roller", 3000, 1000, 800);
        var v1Again = v1.Clone();
        var v2 = EquipmentModelDefinition.Create("eq.cache.test", "2.0.0", "Cache", "conveyor", "builtin:part/roller", 3000, 1000, 800);

        var d1 = resolver.Resolve(v1);
        var d1b = resolver.Resolve(v1Again);
        Assert.Same(d1, d1b);
        Assert.Equal(1, resolver.BuildCount);

        var d2 = resolver.Resolve(v2);
        Assert.NotSame(d1, d2);
        Assert.Equal(2, resolver.BuildCount);
        Assert.Equal("2.0.0", d2.Version);
        Assert.NotEqual(d1.CacheKey, d2.CacheKey);

        var simplified = resolver.Resolve(v1, EquipmentDetailLevel.Simplified);
        Assert.NotSame(d1, simplified);
        Assert.Equal(3, resolver.BuildCount);
        Assert.Equal(EquipmentDetailLevel.Simplified, simplified.Detail);

        // The shared resolver caches each key too: repeated lookups never rebuild.
        var sharedFirst = PlantModelMeshResolver.Shared.Resolve(v2, EquipmentDetailLevel.Simplified);
        int buildsAfterFirst = PlantModelMeshResolver.Shared.BuildCount;
        Assert.Same(sharedFirst, PlantModelMeshResolver.Shared.Resolve(v2, EquipmentDetailLevel.Simplified));
        Assert.Equal(buildsAfterFirst, PlantModelMeshResolver.Shared.BuildCount);

        resolver.Clear();
        Assert.Equal(0, resolver.CacheCount);
        Assert.Equal(0, resolver.BuildCount);
    }

    [Fact]
    public void SimplifiedDetail_IsSingleCategoryColouredSilhouette_WithFewerTriangles()
    {
        var library = EquipmentLibrary.LoadDefault();
        var resolver = new PlantModelMeshResolver();
        var detailed = resolver.Resolve(library.Find("eq.conveyor.belt@1.0.0")!, EquipmentDetailLevel.Detailed);
        var simplified = resolver.Resolve(library.Find("eq.conveyor.belt@1.0.0")!, EquipmentDetailLevel.Simplified);

        Assert.True(simplified.IsSimplified);
        Assert.Single(simplified.Parts);
        Assert.Equal("Silhouette", simplified.Parts[0].Name);
        Assert.Equal(EquipmentMeshKind.Resolved, simplified.Kind);
        Assert.True(simplified.TriangleCount < detailed.TriangleCount);
        Assert.Equal(EquipmentPalette.CategoryColor("conveyor"), simplified.Parts[0].Material.Albedo);
        AssertBoundsInsideEnvelope(simplified);

        // Different categories get distinct, non-flashy colours.
        var categories = new[] { "conveyor", "inspection", "robotics", "machining", "packaging", "sorting", "cleaning", "marking" };
        var colors = categories.Select(EquipmentPalette.CategoryColor).ToList();
        Assert.Equal(categories.Length, colors.Distinct().Count());
        Assert.All(colors, c =>
        {
            Assert.Equal(1f, c.W);
            Assert.InRange(c.X, 0.2f, 0.8f);
            Assert.InRange(c.Y, 0.2f, 0.8f);
            Assert.InRange(c.Z, 0.2f, 0.8f);
        });
        Assert.Equal(PlantSceneBuilder.ResolvedColor, EquipmentPalette.CategoryColor("unknown-category"));

        // The dedicated machining models use the plain category colour, not the amber-tinted placeholder tone.
        var cnc = resolver.Resolve(library.Find("eq.cnc.lathe@2.1.0")!, EquipmentDetailLevel.Detailed);
        var cncLod = resolver.Resolve(library.Find("eq.cnc.lathe@2.1.0")!, EquipmentDetailLevel.Simplified);
        Assert.Equal(EquipmentMeshKind.Resolved, cnc.Kind);
        Assert.Equal(EquipmentMeshKind.Resolved, cncLod.Kind);
        Assert.Single(cncLod.Parts);
        Assert.Equal(EquipmentPalette.CategoryColor("machining"), cncLod.Parts[0].Material.Albedo);
        Assert.True(cncLod.TriangleCount < cnc.TriangleCount);
        Assert.Contains(cnc.Parts, p => p.Material.Albedo == EquipmentPalette.CategoryColor("machining"));

        // Legacy placeholder sources (old manifests) still get the amber-tinted silhouette.
        var legacy = EquipmentModelDefinition.Create("eq.legacy.lathe", "1.0.0", "Legacy lathe", "machining",
            "builtin:placeholder/cnc-lathe", 2600, 2000, 1800);
        var legacyDetailed = resolver.Resolve(legacy, EquipmentDetailLevel.Detailed);
        var legacyLod = resolver.Resolve(legacy, EquipmentDetailLevel.Simplified);
        Assert.Equal(EquipmentMeshKind.Placeholder, legacyDetailed.Kind);
        Assert.Equal(EquipmentMeshKind.Placeholder, legacyLod.Kind);
        Assert.Single(legacyLod.Parts);
        Assert.Equal(EquipmentPalette.PlaceholderTint("machining"), legacyLod.Parts[0].Material.Albedo);
        Assert.NotEqual(EquipmentPalette.PlaceholderTint("machining"), EquipmentPalette.PlaceholderTint("packaging"));
        Assert.True(legacyLod.TriangleCount < legacyDetailed.TriangleCount);
        Assert.True(legacyDetailed.Parts.Single(p => p.Name == "CategoryBand").Material.Albedo == EquipmentPalette.PlaceholderTint("machining"));
        AssertBoundsInsideEnvelope(legacyLod);
    }
}
