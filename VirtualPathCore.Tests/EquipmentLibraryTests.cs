using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Services;
using Xunit;

namespace VirtualPathCore.Tests;

public class EquipmentLibraryTests
{
    private static readonly string[] RequiredIds =
    {
        "eq.conveyor.belt@1.0.0",
        "eq.conveyor.roller@1.0.0",
        "eq.vision.station@1.0.0",
        "eq.sorter.delta@1.0.0",
        "eq.packer.carton@1.0.0",
        "eq.robot.palletizer@1.2.0",
        "eq.wrapper.stretch@1.0.0",
        "eq.cnc.lathe@2.1.0",
        "eq.cnc.vmc850@1.2.0",
        "eq.washer.ultrasonic@1.0.0",
        "eq.marker.laser@1.0.0"
    };

    private static EquipmentModelDefinition Press(
        string version = "1.0.0",
        string name = "Press",
        string category = "forming",
        string source = "builtin:part/roller",
        IEnumerable<string>? tags = null)
        => EquipmentModelDefinition.Create(
            "eq.custom.press", version, name, category, source,
            width: 1200, depth: 800, height: 1000, clearance: 500,
            tags: tags ?? new[] { "press", "forming" },
            description: "Custom press");

    private static string CreateTempDirectory()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-eq-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---------- starter manifest ----------

    [Fact]
    public void StarterManifest_IsPackaged_LoadsAndValidates()
    {
        Assert.True(File.Exists(EquipmentLibrary.DefaultManifestPath), EquipmentLibrary.DefaultManifestPath);

        var library = EquipmentLibrary.LoadDefault();
        Assert.Equal("1.0", library.SchemaVersion);
        Assert.False(string.IsNullOrWhiteSpace(library.Name));
        Assert.NotNull(library.BaseDirectory);
        Assert.Empty(library.Validate());
        Assert.True(library.IsValid());
        Assert.Equal(RequiredIds.Length, library.Models.Count);

        foreach (string required in RequiredIds)
        {
            var model = library.Find(required);
            Assert.NotNull(model);
            Assert.Equal(required, model!.Id);
            Assert.Equal(required.Split('@')[1], model.Version);
            Assert.Equal(required.Split('@')[0], model.BaseId);
            Assert.False(string.IsNullOrWhiteSpace(model.Name));
            Assert.False(string.IsNullOrWhiteSpace(model.Category));
            Assert.False(string.IsNullOrWhiteSpace(model.Source));
            Assert.True(EquipmentSources.IsValidSha256Hex(model.ContentHash));
            Assert.True(model.Footprint.Width > 0f && model.Footprint.Depth > 0f && model.Footprint.Height > 0f);
            Assert.True(model.Clearance >= 0f);
            Assert.NotEmpty(model.Tags);

            // Lookup without a version resolves to the same (latest) entry.
            var latest = library.Find(required.Split('@')[0]);
            Assert.NotNull(latest);
            Assert.Equal(required, latest!.Id);
        }
    }

    [Fact]
    public void StarterManifest_MapsRequiredIdsToRealBuiltins_WithPlaceholdersKeptAsFallback()
    {
        var library = EquipmentLibrary.LoadDefault();

        // Spot checks against the Scenario v1 example footprints.
        var vmc = library.Find("eq.cnc.vmc850@1.2.0")!;
        Assert.Equal((2400f, 2200f, 1000f), (vmc.Footprint.Width, vmc.Footprint.Depth, vmc.Clearance));
        var palletizer = library.Find("eq.robot.palletizer@1.2.0")!;
        Assert.Equal((2600f, 2600f, 1200f), (palletizer.Footprint.Width, palletizer.Footprint.Depth, palletizer.Clearance));
        var vision = library.Find("eq.vision.station@1.0.0")!;
        Assert.Contains("vision", vision.Tags);
        Assert.Contains("quality-gate", vision.Tags);

        // Real builtin mappings point at code that actually exists.
        Assert.Equal("builtin:scene/inspection-line", library.Find("eq.conveyor.belt@1.0.0")!.Source);
        Assert.Equal("builtin:scene/inspection-line", library.Find("eq.vision.station@1.0.0")!.Source);
        Assert.Equal("builtin:part/roller", library.Find("eq.conveyor.roller@1.0.0")!.Source);
        Assert.Equal("builtin:scene/palletizing", library.Find("eq.robot.palletizer@1.2.0")!.Source);
        Assert.Equal("roller", BuiltinEquipmentSources.Find("builtin:part/roller")!.Target);
        Assert.True(BuiltinEquipmentSources.TryGetSceneType("palletizing", out var sceneType) && sceneType == IndustrialSceneType.Palletizing);
        Assert.True(BuiltinEquipmentSources.TryGetSceneType("inspection-line", out sceneType) && sceneType == IndustrialSceneType.InspectionLine);

        // The seven former placeholders now map to dedicated procedural equipment generators.
        var equipModels = new Dictionary<string, string>
        {
            ["eq.sorter.delta@1.0.0"] = "builtin:equip/sorter-delta",
            ["eq.packer.carton@1.0.0"] = "builtin:equip/packer-carton",
            ["eq.wrapper.stretch@1.0.0"] = "builtin:equip/wrapper-stretch",
            ["eq.cnc.lathe@2.1.0"] = "builtin:equip/cnc-lathe",
            ["eq.cnc.vmc850@1.2.0"] = "builtin:equip/cnc-vmc850",
            ["eq.washer.ultrasonic@1.0.0"] = "builtin:equip/washer-ultrasonic",
            ["eq.marker.laser@1.0.0"] = "builtin:equip/marker-laser"
        };
        foreach (var (id, source) in equipModels)
        {
            var model = library.Find(id)!;
            Assert.Equal(source, model.Source);
            var info = BuiltinEquipmentSources.Find(model.Source)!;
            Assert.Equal(BuiltinEquipmentSourceKind.Equipment, info.Kind);
            Assert.True(info.IsReal);
            Assert.False(info.IsPlaceholder);
            Assert.Equal("builtin:equip/" + info.Target, model.Source);
            Assert.True(BuiltinEquipmentSources.IsKnownEquipmentKind(info.Target));
            Assert.Equal(source, BuiltinEquipmentSources.GetEquipSource(info.Target));
            Assert.DoesNotContain("placeholder", model.Description ?? "", StringComparison.OrdinalIgnoreCase);
        }

        int real = 0, placeholders = 0;
        foreach (string id in RequiredIds)
        {
            var model = library.Find(id)!;
            Assert.True(BuiltinEquipmentSources.IsKnown(model.Source), $"{id}: unknown builtin source {model.Source}");
            var info = BuiltinEquipmentSources.Find(model.Source)!;
            if (info.IsPlaceholder)
            {
                placeholders++;
                Assert.Contains("placeholder", model.Description ?? "", StringComparison.OrdinalIgnoreCase);
            }
            else
            {
                real++;
                Assert.False(EquipmentSources.IsPathBased(model.Source));
            }
        }
        Assert.Equal(11, real);
        Assert.Equal(0, placeholders);

        // Every registry entry really exists in code (parts library, scene generator enum or equipment generator).
        var sceneTypes = Enum.GetValues<IndustrialSceneType>();
        Assert.Equal(PartsLibrary.All.Count, BuiltinEquipmentSources.All.Count(s => s.Kind == BuiltinEquipmentSourceKind.Part));
        Assert.Equal(sceneTypes.Length, BuiltinEquipmentSources.All.Count(s => s.Kind == BuiltinEquipmentSourceKind.IndustrialScene));
        Assert.Equal(7, BuiltinEquipmentSources.All.Count(s => s.Kind == BuiltinEquipmentSourceKind.Equipment));
        foreach (var source in BuiltinEquipmentSources.All)
        {
            Assert.True(BuiltinEquipmentSources.IsKnown(source.Source));
            switch (source.Kind)
            {
                case BuiltinEquipmentSourceKind.Part:
                    Assert.NotNull(PartsLibrary.Find(source.Target));
                    break;
                case BuiltinEquipmentSourceKind.IndustrialScene:
                    Assert.True(Enum.TryParse<IndustrialSceneType>(source.Target, out var parsed));
                    Assert.Equal(source.Source, BuiltinEquipmentSources.GetSceneSource(parsed));
                    Assert.True(BuiltinEquipmentSources.TryGetSceneType(BuiltinEquipmentSources.GetSceneId(parsed), out var roundTripped));
                    Assert.Equal(parsed, roundTripped);
                    break;
                case BuiltinEquipmentSourceKind.Equipment:
                    Assert.StartsWith(BuiltinEquipmentSources.EquipPrefix, source.Source);
                    Assert.Equal(BuiltinEquipmentSources.GetEquipSource(source.Target), source.Source);
                    Assert.True(BuiltinEquipmentSources.IsKnownEquipmentKind(source.Target));
                    Assert.False(string.IsNullOrWhiteSpace(source.Description));
                    break;
                case BuiltinEquipmentSourceKind.Placeholder:
                    Assert.StartsWith(BuiltinEquipmentSources.PlaceholderPrefix, source.Source);
                    Assert.False(string.IsNullOrWhiteSpace(source.Description));
                    break;
            }
        }
        Assert.False(BuiltinEquipmentSources.IsPlaceholder("builtin:part/roller"));
        Assert.False(BuiltinEquipmentSources.IsPlaceholder("builtin:equip/cnc-lathe"));
        Assert.False(BuiltinEquipmentSources.IsKnown("builtin:part/does-not-exist"));
        Assert.False(BuiltinEquipmentSources.IsKnownEquipmentKind("no-such-machine"));

        // Legacy placeholder sources stay registered and documented as the explicit fallback for old manifests.
        foreach (string legacy in new[]
        {
            "builtin:placeholder/sorter-delta", "builtin:placeholder/packer-carton", "builtin:placeholder/wrapper-stretch",
            "builtin:placeholder/cnc-lathe", "builtin:placeholder/cnc-vmc850", "builtin:placeholder/washer-ultrasonic",
            "builtin:placeholder/marker-laser"
        })
        {
            Assert.True(BuiltinEquipmentSources.IsPlaceholder(legacy), legacy);
            Assert.True(PlantSceneBuilder.IsPlaceholderSource(legacy), legacy);
        }
    }

    [Fact]
    public void Manifest_RoundTripsJson_AndSaveLoadPreservesBaseDirectory()
    {
        var library = EquipmentLibrary.LoadDefault();
        string json = library.ToJson();
        Assert.Contains("\"schemaVersion\": \"1.0\"", json);
        Assert.Contains("\"contentHash\":", json);
        Assert.Contains("\"footprint\":", json);
        Assert.DoesNotContain("\"baseDirectory\"", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"thumbnails\"", json, StringComparison.OrdinalIgnoreCase);

        var restored = EquipmentLibrary.FromJson(json);
        Assert.Equal(library.Models.Count, restored.Models.Count);
        Assert.Null(restored.BaseDirectory);
        Assert.Empty(restored.Validate(library.BaseDirectory));
        Assert.Equal(json, restored.ToJson());
        Assert.Equal(library.Find("eq.cnc.vmc850@1.2.0")!.ContentHash, restored.Find("eq.cnc.vmc850@1.2.0")!.ContentHash);

        // Optional fields stay absent when null.
        using (var doc = JsonDocument.Parse(json))
        {
            var first = doc.RootElement.GetProperty("models")[0];
            Assert.Equal("eq.conveyor.belt@1.0.0", first.GetProperty("id").GetString());
            Assert.False(first.TryGetProperty("thumbnailPath", out _));
            Assert.Equal(3000f, first.GetProperty("footprint").GetProperty("width").GetSingle());
            Assert.Equal(600f, first.GetProperty("clearance").GetSingle());
        }

        string dir = CreateTempDirectory();
        try
        {
            string path = Path.Combine(dir, "nested", "equipment-library.json");
            library.Save(path);
            var loaded = EquipmentLibrary.Load(path);
            Assert.Equal(Path.GetFullPath(Path.GetDirectoryName(path)!), loaded.BaseDirectory);
            Assert.Empty(loaded.Validate());
            Assert.Equal(library.Models.Count, loaded.Models.Count);
            Assert.Equal(json, loaded.ToJson());
            Assert.Equal(library.Find("eq.robot.palletizer@1.2.0")!.ContentHash, loaded.Find("eq.robot.palletizer@1.2.0")!.ContentHash);
            Assert.Throws<FileNotFoundException>(() => EquipmentLibrary.Load(Path.Combine(dir, "missing.json")));
            Assert.Throws<InvalidDataException>(() => EquipmentLibrary.FromJson(""));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ---------- lookup / versions ----------

    [Fact]
    public void Find_ResolvesExactVersion_AndLatestBySemver()
    {
        var library = new EquipmentLibrary();
        library.AddOrUpdate(Press("1.0.0"));
        library.AddOrUpdate(Press("1.10.0"));
        library.AddOrUpdate(Press("1.2.0"));

        // Semantic comparison: 1.10.0 > 1.2.0 > 1.0.0 (not string order).
        Assert.Equal("1.10.0", library.Find("eq.custom.press")!.Version);
        Assert.Equal("1.2.0", library.Find("eq.custom.press@1.2.0")!.Version);
        Assert.Equal("1.0.0", library.Find("eq.custom.press@1.0.0")!.Version);
        Assert.Equal("1.10.0", library.Find("eq.custom.press@1.10.0")!.Version);
        Assert.Equal("eq.custom.press@1.2.0", library.Find("eq.custom.press@1.2.0")!.Id);

        Assert.Null(library.Find("eq.custom.press@9.9.9"));
        Assert.Null(library.Find("eq.unknown"));
        Assert.Null(library.Find("eq.custom.press@1.2"));
        Assert.Null(library.Find(null));
        Assert.Null(library.Find(""));
        Assert.Null(library.Find("not a valid id!"));

        Assert.Equal(new[] { "1.0.0", "1.2.0", "1.10.0" }, library.FindAll("eq.custom.press").Select(m => m.Version).ToArray());
        Assert.Equal("1.2.0", Assert.Single(library.FindAll("eq.custom.press@1.2.0")).Version);
        Assert.Empty(library.FindAll("eq.unknown"));
        Assert.Empty(library.FindAll("bad id"));

        Assert.True(library.Contains("eq.custom.press"));
        Assert.True(library.Contains("eq.custom.press@1.10.0"));
        Assert.False(library.Contains("eq.custom.press@2.0.0"));
        Assert.True(library.TryFind("eq.custom.press", out var found));
        Assert.Equal("1.10.0", found.Version);
        Assert.False(library.TryFind("eq.missing", out _));
    }

    [Fact]
    public void AddOrUpdate_ReplacesSameVersion_AndRecomputesHash()
    {
        var library = new EquipmentLibrary();
        var first = library.AddOrUpdate(Press(name: "Press"));
        string firstHash = first.ContentHash;
        Assert.Single(library.Models);
        Assert.True(EquipmentSources.IsValidSha256Hex(firstHash));

        var updated = library.AddOrUpdate(Press(name: "Press Updated"));
        Assert.Single(library.Models);
        Assert.Same(updated, library.Models[0]);
        Assert.Equal("Press Updated", library.Find("eq.custom.press")!.Name);
        Assert.NotEqual(firstHash, updated.ContentHash);

        library.AddOrUpdate(Press("1.1.0", "Press 1.1"));
        Assert.Equal(2, library.Models.Count);
        Assert.Equal("1.1.0", library.Find("eq.custom.press")!.Version);
        Assert.Equal("1.0.0", library.Find("eq.custom.press@1.0.0")!.Version);
        Assert.Empty(library.Validate());

        var rejected = Assert.Throws<EquipmentLibraryValidationException>(() =>
            library.AddOrUpdate(EquipmentModelDefinition.Create("eq.custom.press", "1.2.0", "Press", "forming", "builtin:missing/nope", 100, 100, 100)));
        Assert.Contains(rejected.Issues, i => i.Code == "source_unknown_builtin");
        Assert.Equal(2, library.Models.Count); // failed add leaves the library untouched
    }

    [Fact]
    public void Remove_HandlesVersionedAndUnversionedIds()
    {
        var library = new EquipmentLibrary();
        library.AddOrUpdate(Press("1.0.0"));
        library.AddOrUpdate(Press("1.1.0"));
        library.AddOrUpdate(Press("1.2.0"));

        Assert.True(library.Remove("eq.custom.press@1.2.0"));
        Assert.Null(library.Find("eq.custom.press@1.2.0"));
        Assert.Equal(2, library.Models.Count);
        Assert.Equal("1.1.0", library.Find("eq.custom.press")!.Version);
        Assert.False(library.Remove("eq.custom.press@1.2.0"));

        Assert.True(library.Remove("eq.custom.press")); // unversioned: removes every version
        Assert.Empty(library.Models);
        Assert.Null(library.Find("eq.custom.press"));
        Assert.False(library.Remove("eq.custom.press"));
        Assert.False(library.Remove(null));
        Assert.False(library.Remove(""));
    }

    // ---------- content hash ----------

    [Fact]
    public void MetadataHash_IsDeterministic_AndSensitiveToMetadata()
    {
        var a = Press(tags: new[] { "press", "forming" });
        var b = Press(tags: new[] { "forming", "press" }); // tag order must not matter
        string hash = EquipmentLibrary.ComputeMetadataHash(a);

        Assert.Equal("e9836e32e53592a8495ecc3dfb1b775f9c1fcffc4ec4e3cea86691860b180155", hash);
        Assert.Equal(hash, EquipmentLibrary.ComputeMetadataHash(b));
        Assert.Equal(hash, new EquipmentLibrary().ComputeContentHash(a));
        Assert.True(EquipmentSources.IsValidSha256Hex(hash));
        Assert.Equal(hash.ToLowerInvariant(), hash);

        var renamed = a.Clone();
        renamed.Name = "Press 2";
        Assert.NotEqual(hash, EquipmentLibrary.ComputeMetadataHash(renamed));

        var resized = a.Clone();
        resized.Footprint.Width = 1300;
        Assert.NotEqual(hash, EquipmentLibrary.ComputeMetadataHash(resized));

        var redescribed = a.Clone();
        redescribed.Description = "Changed";
        Assert.NotEqual(hash, EquipmentLibrary.ComputeMetadataHash(redescribed));

        Assert.NotEqual(hash, EquipmentLibrary.ComputeMetadataHash(Press("1.0.1", tags: new[] { "press", "forming" })));

        Assert.Equal("1.2.4", EquipmentVersioning.Bump("1.2.3", EquipmentVersionBump.Patch));
        Assert.Equal("1.3.0", EquipmentVersioning.Bump("1.2.3", EquipmentVersionBump.Minor));
        Assert.Equal("2.0.0", EquipmentVersioning.Bump("1.2.3", EquipmentVersionBump.Major));
        Assert.Throws<FormatException>(() => EquipmentVersioning.Bump("1.2", EquipmentVersionBump.Patch));
    }

    [Fact]
    public void PathBasedModel_HashesFileBytes_TracksChangesAndValidatesFiles()
    {
        string dir = CreateTempDirectory();
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "models"));
            string modelPath = Path.Combine(dir, "models", "press.glb");
            string thumbPath = Path.Combine(dir, "models", "press.png");
            byte[] v1 = Encoding.UTF8.GetBytes("glb fixture bytes v1");
            File.WriteAllBytes(modelPath, v1);
            File.WriteAllBytes(thumbPath, new byte[] { 1, 2, 3 });

            var definition = EquipmentModelDefinition.Create(
                "eq.custom.press", "1.0.0", "Press", "forming", "models/press.glb",
                1200, 800, 1000, 500, new[] { "press" }, "File-backed press", thumbnailPath: "models/press.png");
            var library = new EquipmentLibrary();
            library.AddOrUpdate(definition, dir);

            string expectedV1 = Convert.ToHexString(SHA256.HashData(v1)).ToLowerInvariant();
            Assert.Equal(expectedV1, definition.ContentHash);
            Assert.NotEqual(EquipmentLibrary.ComputeMetadataHash(definition), definition.ContentHash);
            Assert.Empty(library.Validate(dir));

            // Overwrite the file: the stored hash becomes stale, refresh picks up the new bytes.
            byte[] v2 = Encoding.UTF8.GetBytes("glb fixture bytes v2 - longer payload");
            File.WriteAllBytes(modelPath, v2);
            var stale = library.Validate(dir);
            Assert.Contains(stale, i => i.Code == "content_hash_mismatch" && i.Path == "models[0].contentHash");
            Assert.Equal(1, library.RefreshContentHashes(dir));
            string expectedV2 = Convert.ToHexString(SHA256.HashData(v2)).ToLowerInvariant();
            Assert.Equal(expectedV2, definition.ContentHash);
            Assert.Empty(library.Validate(dir));
            Assert.Equal(0, library.RefreshContentHashes(dir));

            // Save relative to the same directory and reload: BaseDirectory keeps relative sources valid.
            string manifestPath = Path.Combine(dir, "equipment-library.json");
            library.Save(manifestPath);
            var loaded = EquipmentLibrary.Load(manifestPath);
            Assert.Empty(loaded.Validate());
            var loadedModel = loaded.Find("eq.custom.press@1.0.0")!;
            Assert.Equal(expectedV2, loadedModel.ContentHash);
            Assert.Equal("models/press.glb", loadedModel.Source);
            Assert.Equal("models/press.png", loadedModel.ThumbnailPath);

            // A manifest checked from the wrong directory reports the missing referenced file.
            var fromElsewhere = loaded.Validate(Path.GetTempPath());
            Assert.Contains(fromElsewhere, i => i.Code == "source_file_missing");
            Assert.Contains(fromElsewhere, i => i.Code == "thumbnail_file_missing");
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    // ---------- validation ----------

    [Fact]
    public void Validation_ReportsStructuralAndReferenceProblems()
    {
        string dir = CreateTempDirectory();
        try
        {
            var library = new EquipmentLibrary();

            var valid = Press();
            valid.ContentHash = library.ComputeContentHash(valid, dir);
            library.Models.Add(valid);
            library.Models.Add(valid.Clone()); // duplicate id

            var bad = EquipmentModelDefinition.Create("eq.b", "1.0.0", "", "", "builtin:missing/nope", -1, 100, 100, -5, new[] { "x", "x", "" });
            bad.Version = "2.0.0";
            bad.ContentHash = "xyz";
            library.Models.Add(bad);

            library.Models.Add(EquipmentModelDefinition.Create("eq.c", "1.0.0", "C", "cat", "models/missing.glb", 100, 100, 100));
            library.Models.Add(EquipmentModelDefinition.Create("eq.d", "1.0.0", "D", "cat", "../escape.glb", 100, 100, 100));

            var wrongExtension = Press("1.0.0", name: "Notes", source: "models/notes.txt");
            wrongExtension.Id = "eq.notes@1.0.0";
            wrongExtension.ContentHash = new string('a', 64);
            library.Models.Add(wrongExtension);

            var badId = Press("1.0.0", name: "Bad Id");
            badId.Id = "bad id";
            badId.ContentHash = new string('b', 64);
            library.Models.Add(badId);

            var badThumb = Press("1.0.0", name: "Thumb");
            badThumb.Id = "eq.thumb@1.0.0";
            badThumb.ThumbnailPath = "models/missing.png";
            badThumb.ContentHash = library.ComputeContentHash(badThumb, dir);
            library.Models.Add(badThumb);

            var escapeThumb = Press("1.0.0", name: "EscapeThumb");
            escapeThumb.Id = "eq.thumb2@1.0.0";
            escapeThumb.ThumbnailPath = "../thumb.png";
            escapeThumb.ContentHash = library.ComputeContentHash(escapeThumb, dir);
            library.Models.Add(escapeThumb);

            library.Models.Add(null!);
            library.Models[0].ContentHash = library.ComputeContentHash(library.Models[0], dir);
            library.Models[1].ContentHash = library.Models[0].ContentHash;

            var issues = library.Validate(dir);
            var codes = issues.Select(i => i.Code).ToHashSet();
            Assert.Contains("duplicate_id", codes);
            Assert.Contains("model_required", codes);
            Assert.Contains("id_invalid", codes);
            Assert.Contains("name_required", codes);
            Assert.Contains("category_required", codes);
            Assert.Contains("source_unknown_builtin", codes);
            Assert.Contains("source_file_missing", codes);
            Assert.Contains("source_path_invalid", codes);
            Assert.Contains("source_extension_invalid", codes);
            Assert.Contains("thumbnail_file_missing", codes);
            Assert.Contains("thumbnail_path_invalid", codes);
            Assert.Contains("version_mismatch", codes);
            Assert.Contains("footprint_invalid", codes);
            Assert.Contains("clearance_invalid", codes);
            Assert.Contains("tag_duplicate", codes);
            Assert.Contains("tag_invalid", codes);
            Assert.Contains("content_hash_invalid", codes);

            var ex = Assert.Throws<EquipmentLibraryValidationException>(() => library.EnsureValid(dir));
            Assert.Equal(issues.Count, ex.Issues.Count);
            Assert.False(library.IsValid(dir));

            var unsupported = new EquipmentLibrary { SchemaVersion = "2.0" };
            Assert.Contains(unsupported.Validate(dir), i => i.Code == "unsupported_schema_version");

            // AddOrUpdate validates and never registers an invalid candidate.
            var fresh = new EquipmentLibrary();
            var addEx = Assert.Throws<EquipmentLibraryValidationException>(() => fresh.AddOrUpdate(
                EquipmentModelDefinition.Create("eq.x", "1.0.0", "X", "cat", "models/nope.glb", 100, 100, 100), dir));
            Assert.Contains(addEx.Issues, i => i.Code == "source_file_missing");
            Assert.Empty(fresh.Models);

            var idEx = Assert.Throws<EquipmentLibraryValidationException>(() => fresh.AddOrUpdate(new EquipmentModelDefinition
            {
                Id = "eq.no-version",
                Version = "1.0.0",
                Name = "X",
                Category = "cat",
                Source = "builtin:part/roller",
                Footprint = new EquipmentFootprint { Width = 100, Depth = 100, Height = 100 }
            }));
            Assert.Contains(idEx.Issues, i => i.Code == "id_invalid");
            Assert.Empty(fresh.Models);

            // Zero sizes are allowed (non-negative), negative clearance is not.
            var zeroSize = Press("1.0.0", name: "Zero");
            zeroSize.Id = "eq.zero@1.0.0";
            zeroSize.Footprint = new EquipmentFootprint { Width = 0, Depth = 0, Height = 0 };
            zeroSize.Clearance = 0;
            fresh.AddOrUpdate(zeroSize);
            Assert.Empty(fresh.Validate());
            Assert.Null(fresh.Find("eq.missing"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Validation_FlagsStaleHash_ForBuiltinMetadata()
    {
        var library = new EquipmentLibrary();
        var model = library.AddOrUpdate(Press());
        Assert.Empty(library.Validate());

        model.Description = "Edited without refreshing the hash";
        var issues = library.Validate();
        Assert.Contains(issues, i => i.Code == "content_hash_mismatch" && i.Path == "models[0].contentHash");

        string refreshed = library.RefreshContentHash(model);
        Assert.Equal(refreshed, model.ContentHash);
        Assert.Empty(library.Validate());
    }

    // ---------- search / version bump ----------

    [Fact]
    public void Search_FiltersByCategoryTagsAndText()
    {
        var library = EquipmentLibrary.LoadDefault();

        var conveyors = library.Search(category: "conveyor");
        Assert.Equal(2, conveyors.Count);
        Assert.All(conveyors, m => Assert.Equal("conveyor", m.Category));
        Assert.Equal(2, library.Search(category: "CONVEYOR").Count);

        var machining = library.Search(tags: new[] { "machining" });
        Assert.Equal(2, machining.Count);
        Assert.All(machining, m => Assert.Equal("machining", m.Category));

        var mill = library.Search(tags: new[] { "cnc", "milling" });
        Assert.Equal("eq.cnc.vmc850@1.2.0", Assert.Single(mill).Id);
        var cncEither = library.Search(tags: new[] { "cnc", "milling" }, matchAllTags: false);
        Assert.Equal(2, cncEither.Count);

        var packaging = library.Search(category: "packaging", tags: new[] { "packaging" });
        Assert.Equal(2, packaging.Count);

        var vmc = library.Search(text: "VMC850");
        Assert.Equal("eq.cnc.vmc850@1.2.0", Assert.Single(vmc).Id);
        Assert.Equal("eq.marker.laser@1.0.0", Assert.Single(library.Search(text: "laser")).Id);
        Assert.Single(library.Search(tags: new[] { "vision" }));

        Assert.Empty(library.Search(category: "nope"));
        Assert.Empty(library.Search(tags: new[] { "nope" }));
        Assert.Empty(library.Search(text: "zzz-no-match"));
        Assert.Equal(library.Models.Count, library.Search().Count);

        // latestOnly collapses versions of the same base id.
        var custom = new EquipmentLibrary();
        custom.AddOrUpdate(Press("1.0.0", name: "Press Gen 1"));
        custom.AddOrUpdate(Press("1.1.0", name: "Press Gen 2"));
        Assert.Equal(2, custom.Search(text: "Press").Count);
        var latest = custom.Search(text: "Press", latestOnly: true);
        Assert.Equal("1.1.0", Assert.Single(latest).Version);
    }

    [Fact]
    public void BumpVersion_AndPublishNewVersion_KeepOldVersionsResolvable()
    {
        var library = new EquipmentLibrary();
        var v1 = library.AddOrUpdate(Press("1.2.3", name: "Press"));
        string v1Hash = v1.ContentHash;
        Assert.Empty(library.Validate());

        var patch = library.BumpVersion(v1);
        Assert.Equal("1.2.4", patch.Version);
        Assert.Equal("eq.custom.press@1.2.4", patch.Id);
        Assert.Equal("eq.custom.press", patch.BaseId);
        Assert.NotEqual(v1Hash, patch.ContentHash);
        Assert.NotSame(v1, patch);
        Assert.Equal("1.2.3", v1.Version); // original untouched
        Assert.Equal(v1Hash, v1.ContentHash);
        Assert.Single(library.Models); // BumpVersion alone does not register

        var minor = library.BumpVersion(v1, EquipmentVersionBump.Minor);
        Assert.Equal("1.3.0", minor.Version);
        Assert.Equal("eq.custom.press@1.3.0", minor.Id);
        var major = library.BumpVersion(v1, EquipmentVersionBump.Major);
        Assert.Equal("2.0.0", major.Version);
        Assert.Equal("eq.custom.press@2.0.0", major.Id);

        var published = library.PublishNewVersion("eq.custom.press", EquipmentVersionBump.Minor);
        Assert.Equal("1.3.0", published.Version);
        Assert.Equal("eq.custom.press@1.3.0", published.Id);
        Assert.Equal(2, library.Models.Count);
        Assert.Equal("1.3.0", library.Find("eq.custom.press")!.Version); // newest by semver
        Assert.Equal("1.2.3", library.Find("eq.custom.press@1.2.3")!.Version); // old version still resolvable
        Assert.Empty(library.Validate());

        var next = library.PublishNewVersion("eq.custom.press@1.3.0", EquipmentVersionBump.Patch);
        Assert.Equal("1.3.1", next.Version);
        Assert.Equal(3, library.Models.Count);
        Assert.Equal("1.3.1", library.Find("eq.custom.press")!.Version);
        Assert.Equal(new[] { "1.2.3", "1.3.0", "1.3.1" }, library.FindAll("eq.custom.press").Select(m => m.Version).ToArray());
        Assert.Empty(library.Validate());

        Assert.Throws<KeyNotFoundException>(() => library.PublishNewVersion("eq.missing"));
        var invalid = v1.Clone();
        invalid.Id = "not-versioned";
        Assert.Throws<ArgumentException>(() => library.BumpVersion(invalid));
        Assert.False(BuiltinEquipmentSources.TryGetSceneType("not-a-scene", out _));
    }

    [Fact]
    public void ModelIdHelpers_ValidateAndParseIdentifiers()
    {
        Assert.True(EquipmentModelId.IsValid("eq.cnc.vmc850@1.2.0"));
        Assert.True(EquipmentModelId.IsValid("eq.cnc.vmc850"));
        Assert.True(EquipmentModelId.IsValid("eq.conveyor.roller@1.0.0"));
        Assert.False(EquipmentModelId.IsValid("eq.cnc.vmc850@1.2"));
        Assert.False(EquipmentModelId.IsValid("eq.cnc.vmc850@v1.2.0"));
        Assert.False(EquipmentModelId.IsValid("@1.2.0"));
        Assert.False(EquipmentModelId.IsValid("-eq"));
        Assert.False(EquipmentModelId.IsValid("eq with space"));
        Assert.False(EquipmentModelId.IsValid(null));
        Assert.False(EquipmentModelId.IsValid(new string('a', 129)));
        Assert.True(EquipmentModelId.IsValid(new string('a', 128)));

        Assert.True(EquipmentModelId.TryParse("eq.cnc.vmc850@1.2.0", out string baseId, out string? version));
        Assert.Equal("eq.cnc.vmc850", baseId);
        Assert.Equal("1.2.0", version);
        Assert.True(EquipmentModelId.IsVersioned("eq.cnc.vmc850@1.2.0"));

        Assert.True(EquipmentModelId.TryParse("eq.cnc.vmc850", out baseId, out version));
        Assert.Equal("eq.cnc.vmc850", baseId);
        Assert.Null(version);
        Assert.False(EquipmentModelId.IsVersioned("eq.cnc.vmc850"));

        Assert.False(EquipmentModelId.TryParse("eq.bad@1.2", out _, out _));
        Assert.Equal("eq.x@1.2.3", EquipmentModelId.Format("eq.x", "1.2.3"));
        Assert.Throws<ArgumentException>(() => EquipmentModelId.Format("eq.x", "1.2"));
        Assert.True(EquipmentModelId.CompareVersions("1.10.0", "1.2.0") > 0);
        Assert.True(EquipmentModelId.CompareVersions("2.0.0", "1.9.9") > 0);
        Assert.Equal(0, EquipmentModelId.CompareVersions("1.2.3", "1.2.3"));
        Assert.Equal((1, 2, 3), EquipmentModelId.ParseVersion("1.2.3"));

        Assert.True(EquipmentSources.IsBuiltin("builtin:part/roller"));
        Assert.False(EquipmentSources.IsBuiltin("models/press.glb"));
        Assert.True(EquipmentSources.IsPathBased("models/press.glb"));
        Assert.True(EquipmentSources.IsSafeRelativePath("models/press.glb"));
        Assert.True(EquipmentSources.IsSafeRelativePath("models\\press.glb"));
        Assert.False(EquipmentSources.IsSafeRelativePath("../press.glb"));
        Assert.False(EquipmentSources.IsSafeRelativePath("models/../../press.glb"));
        Assert.False(EquipmentSources.IsSafeRelativePath("/abs/press.glb"));
        Assert.False(EquipmentSources.IsSafeRelativePath("C:\\models\\press.glb"));
        Assert.False(EquipmentSources.IsSafeRelativePath("https://example.com/press.glb"));
        Assert.True(EquipmentSources.IsSupportedModelFile("models/press.GLB"));
        Assert.True(EquipmentSources.IsSupportedModelFile("models/press.gltf"));
        Assert.False(EquipmentSources.IsSupportedModelFile("models/press.obj"));
        Assert.True(EquipmentSources.IsValidSha256Hex(new string('a', 64)));
        Assert.False(EquipmentSources.IsValidSha256Hex(new string('A', 64)));
        Assert.False(EquipmentSources.IsValidSha256Hex("abc"));
    }
}
