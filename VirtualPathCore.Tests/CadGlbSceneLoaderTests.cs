using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Silk.NET.Maths;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// CAD reference geometry: <see cref="CadGlbSceneLoader"/> turns a converted <c>model.glb</c> into a tagged,
/// non-persisted scene root (mm → m) through the existing glTF importer, gracefully handles missing / broken
/// files, and the main editor loads / replaces / toggles it alongside plant visuals and playback colouring.
/// </summary>
public class CadGlbSceneLoaderTests
{
    // ---------- tiny GLB fixture writer ----------

    private static string WriteTinyGlb(string directory, string fileName = "model.glb",
        string rootName = "drawing", string wallName = "WALLS", string partName = "PART_A")
    {
        Directory.CreateDirectory(directory);
        string path = Path.Combine(directory, fileName);

        float[] wallPositions = { 0, 0, 0, 1000, 0, 0, 1000, 100, 1000, 0, 100, 1000 }; // 1000 × 100 × 1000 mm quad
        ushort[] wallIndices = { 0, 1, 2, 0, 2, 3 };
        float[] partPositions = { 0, 0, 2000, 500, 0, 2000, 0, 500, 2000 };
        byte[] partIndices = { 0, 1, 2 };

        using var bin = new MemoryStream();
        void WriteFloats(float[] values)
        {
            foreach (float v in values) bin.Write(BitConverter.GetBytes(v));
        }
        WriteFloats(wallPositions);
        int wallIdxOffset = (int)bin.Position;
        foreach (ushort i in wallIndices) bin.Write(BitConverter.GetBytes(i));
        WriteFloats(partPositions);
        int partIdxOffset = (int)bin.Position;
        bin.Write(partIndices);
        while (bin.Length % 4 != 0) bin.WriteByte(0);
        byte[] binBytes = bin.ToArray();

        string json = $$"""
        {
          "asset": { "version": "2.0", "generator": "VirtualPathCore.Tests" },
          "scene": 0,
          "scenes": [ { "name": "scene", "nodes": [ 0 ] } ],
          "nodes": [
            { "name": "{{rootName}}", "children": [ 1, 2 ] },
            { "name": "{{wallName}}", "mesh": 0, "translation": [ 1000.0, 0.0, -2000.0 ] },
            { "name": "{{partName}}", "mesh": 1 }
          ],
          "meshes": [
            { "name": "wall", "primitives": [ { "attributes": { "POSITION": 0 }, "indices": 1, "material": 0 } ] },
            { "name": "part", "primitives": [ { "attributes": { "POSITION": 2 }, "indices": 3, "material": 1 } ] }
          ],
          "materials": [
            { "name": "Layer WALLS", "pbrMetallicRoughness": { "baseColorFactor": [ 0.2, 0.6, 0.9, 1.0 ], "metallicFactor": 0.0, "roughnessFactor": 0.8 } },
            { "name": "Layer PART", "pbrMetallicRoughness": { "baseColorFactor": [ 0.9, 0.4, 0.1, 1.0 ], "metallicFactor": 0.5, "roughnessFactor": 0.4 } }
          ],
          "accessors": [
            { "bufferView": 0, "componentType": 5126, "count": 4, "type": "VEC3", "min": [ 0, 0, 0 ], "max": [ 1000, 100, 1000 ] },
            { "bufferView": 1, "componentType": 5123, "count": 6, "type": "SCALAR" },
            { "bufferView": 2, "componentType": 5126, "count": 3, "type": "VEC3", "min": [ 0, 0, 2000 ], "max": [ 500, 500, 2000 ] },
            { "bufferView": 3, "componentType": 5121, "count": 3, "type": "SCALAR" }
          ],
          "bufferViews": [
            { "buffer": 0, "byteOffset": 0, "byteLength": 48, "target": 34962 },
            { "buffer": 0, "byteOffset": {{wallIdxOffset}}, "byteLength": 12, "target": 34963 },
            { "buffer": 0, "byteOffset": 60, "byteLength": 36, "target": 34962 },
            { "buffer": 0, "byteOffset": {{partIdxOffset}}, "byteLength": 3, "target": 34963 }
          ],
          "buffers": [ { "byteLength": {{binBytes.Length}} } ]
        }
        """;

        byte[] jsonBytes = Encoding.UTF8.GetBytes(json);
        int jsonPad = (4 - jsonBytes.Length % 4) % 4;
        int totalLength = 12 + 8 + jsonBytes.Length + jsonPad + 8 + binBytes.Length;
        using (var stream = File.Create(path))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(0x46546C67u); // "glTF"
            writer.Write(2u);
            writer.Write((uint)totalLength);
            writer.Write((uint)(jsonBytes.Length + jsonPad));
            writer.Write(0x4E4F534Au); // "JSON"
            writer.Write(jsonBytes);
            for (int i = 0; i < jsonPad; i++) writer.Write((byte)0x20);
            writer.Write((uint)binBytes.Length);
            writer.Write(0x004E4942u); // "BIN\0"
            writer.Write(binBytes);
        }
        return path;
    }

    private static CadImportResult FakeResult(string glbPath, string outputDirectory, string inputName = "cell.dxf")
    {
        string inputPath = Path.Combine(outputDirectory, inputName);
        var metadata = CadTestEnv.SampleMetadata("dxf", CadSynthetic.SampleSha, inputPath);
        return new CadImportResult
        {
            InputPath = inputPath,
            OutputDirectory = outputDirectory,
            GlbPath = glbPath,
            MetadataPath = Path.Combine(outputDirectory, "metadata.json"),
            Metadata = metadata
        };
    }

    // ---------- loader unit tests ----------

    [Fact]
    public void LoadGlb_ImportsNodeHierarchyMaterials_AndWrapsWithMillimetreToMetreScale()
    {
        string dir = CadTestEnv.NewTempDirectory("vp-glb-load-");
        try
        {
            string glb = WriteTinyGlb(dir);
            var result = CadGlbSceneLoader.LoadGlb(glb, "assembly");

            Assert.True(result.Loaded, result.Error);
            Assert.Null(result.Error);
            Assert.Equal(glb, result.GlbPath);
            Assert.Equal("assembly", result.SourceName);
            Assert.Equal(CadGlbSceneLoader.DefaultUnitScale, result.UnitScale);
            Assert.Equal(3, result.TriangleCount); // quad (2 tris) + triangle (1 tri)
            Assert.Equal(2, result.MeshObjectCount);
            Assert.NotNull(result.Root);

            var root = result.Root!;
            Assert.True(CadGlbSceneLoader.IsCadReferenceObject(root));
            Assert.Equal("1", root.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceMarker));
            Assert.Equal(glb, root.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceSourceProperty));
            Assert.Equal("root", root.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceRoleProperty));
            Assert.Equal("CAD Reference · assembly", root.Name); // fallback template outside the UI
            Assert.Null(root.SceneObject.MeshBlueprint);
            Assert.Equal(new Vector3D<float>(0.001f, 0.001f, 0.001f), root.SceneObject.Transform.Scale);

            // glTF scene root "drawing" sits under the wrapper; its two layer nodes carry the geometry.
            var drawing = Assert.Single(root.Children);
            Assert.Equal("drawing", drawing.Name);
            Assert.Equal(2, drawing.Children.Count);
            var walls = drawing.Children.Single(c => c.Name == "WALLS");
            var part = drawing.Children.Single(c => c.Name == "PART_A");
            Assert.Equal(new[] { walls, part }, result.MeshObjects.ToArray());
            Assert.Equal("geometry", walls.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceRoleProperty));
            Assert.True(CadGlbSceneLoader.IsCadReferenceObjectOrDescendant(walls));
            Assert.True(CadGlbSceneLoader.IsCadReferenceObjectOrDescendant(part));
            Assert.False(CadGlbSceneLoader.IsCadReferenceObject(walls));
            Assert.False(CadGlbSceneLoader.IsCadReferenceObjectOrDescendant(null));

            // Geometry stays in source millimetres; the wrapper scale converts to scene metres (node translation 1000,0,-2000 → 1,0,-2 m).
            Assert.Equal(4, walls.SceneObject.MeshBlueprint!.Vertices.Length);
            Assert.Equal(6, walls.SceneObject.MeshBlueprint.Indices.Length);
            Assert.Equal(3, part.SceneObject.MeshBlueprint!.Vertices.Length);
            Assert.Equal(1000f, walls.SceneObject.MeshBlueprint.Vertices.Max(v => v.Position.X));
            Assert.Equal("Layer WALLS", walls.SceneObject.Material!.Name);
            Assert.Equal(new Vector4D<float>(0.2f, 0.6f, 0.9f, 1f), walls.SceneObject.Material.Albedo);
            Assert.Equal(0f, walls.SceneObject.Material.Metallic, 3);
            Assert.Equal(0.8f, walls.SceneObject.Material.Roughness, 3);
            Assert.Equal("Layer PART", part.SceneObject.Material!.Name);
            Assert.Equal(0.5f, part.SceneObject.Material.Metallic, 3);
            var wallWorld = walls.SceneObject.Transform.WorldMatrix;
            Assert.Equal(1.0f, wallWorld.M41, 3);
            Assert.Equal(0.0f, wallWorld.M42, 3);
            Assert.Equal(-2.0f, wallWorld.M43, 3);

            // World bounds via picking honour the wrapper scale: the wall node (raw x 0…1000 mm, translation +1000 mm)
            // spans world x 1…2 m; the triangle at the origin spans x 0…0.5 m → union x 0…2 m.
            Bounds3 bounds = PickingService.GetWorldBounds(root)!.Value;
            Assert.Equal(2.0f, bounds.Max.X - bounds.Min.X, 2);
            Assert.Equal(0f, bounds.Min.X, 2);
            Assert.Equal(4.0f, bounds.Max.Z - bounds.Min.Z, 2); // wall z -2…-1 m, part at z = 2 m

            // Toggle helper walks the tree because the renderer checks each object's Active flag.
            CadGlbSceneLoader.SetSubtreeActive(root, false);
            Assert.All(new[] { root, drawing, walls, part }, vm => Assert.False(vm.SceneObject.Active));
            CadGlbSceneLoader.SetSubtreeActive(root, true);
            Assert.All(new[] { root, drawing, walls, part }, vm => Assert.True(vm.SceneObject.Active));
            CadGlbSceneLoader.SetSubtreeActive(null, false); // safe
        }
        finally
        {
            CadTestEnv.TryDelete(dir);
        }
    }

    [Fact]
    public void LoadGlb_UnitScaleCanBeOverridden_AndNullInputIsSafe()
    {
        string dir = CadTestEnv.NewTempDirectory("vp-glb-scale-");
        try
        {
            string glb = WriteTinyGlb(dir);
            var metres = CadGlbSceneLoader.LoadGlb(glb, unitScale: 1f);
            Assert.True(metres.Loaded);
            Assert.Equal(Vector3D<float>.One, metres.Root!.SceneObject.Transform.Scale); // unit scale → identity, no scale wrapper

            Assert.False(CadGlbSceneLoader.LoadGlb(null).Loaded);
            Assert.False(CadGlbSceneLoader.LoadGlb("").Loaded);
            Assert.Null(CadGlbSceneLoader.Load((CadImportResult?)null).Root);
            Assert.False(CadGlbSceneLoader.Load((CadImportResult?)null).Loaded);
            Assert.False(CadGlbSceneLoader.Load((PlantCadSource?)null).Loaded);
        }
        finally
        {
            CadTestEnv.TryDelete(dir);
        }
    }

    [Fact]
    public void MissingOrMalformedFiles_ReturnFailureWithError_NeverThrow()
    {
        string dir = CadTestEnv.NewTempDirectory("vp-glb-bad-");
        try
        {
            string missing = Path.Combine(dir, "nope.glb");
            var missingResult = CadGlbSceneLoader.LoadGlb(missing);
            Assert.False(missingResult.Loaded);
            Assert.Null(missingResult.Root);
            Assert.Contains("not found", missingResult.Error!);
            Assert.Equal(missing, missingResult.GlbPath);

            string garbage = Path.Combine(dir, "garbage.glb");
            File.WriteAllText(garbage, "this is definitely not a glb");
            var garbageResult = CadGlbSceneLoader.LoadGlb(garbage);
            Assert.False(garbageResult.Loaded);
            Assert.Null(garbageResult.Root);
            Assert.False(string.IsNullOrWhiteSpace(garbageResult.Error));

            string empty = Path.Combine(dir, "empty.glb");
            File.WriteAllBytes(empty, Array.Empty<byte>());
            Assert.False(CadGlbSceneLoader.LoadGlb(empty).Loaded);

            // A GLB with a valid header but no mesh geometry is reported as "no mesh geometry" (not an exception).
            string headerOnly = Path.Combine(dir, "header-only.glb");
            using (var stream = File.Create(headerOnly))
            using (var writer = new BinaryWriter(stream))
            {
                byte[] json = Encoding.UTF8.GetBytes("{ \"asset\": { \"version\": \"2.0\" }, \"nodes\": [ { \"name\": \"root\" } ] }  ");
                writer.Write(0x46546C67u); writer.Write(2u); writer.Write((uint)(12 + 8 + json.Length));
                writer.Write((uint)json.Length); writer.Write(0x4E4F534Au); writer.Write(json);
            }
            var emptyGeom = CadGlbSceneLoader.LoadGlb(headerOnly);
            Assert.False(emptyGeom.Loaded);
            Assert.Null(emptyGeom.Root);
            Assert.False(string.IsNullOrWhiteSpace(emptyGeom.Error));

            // An importer that throws is contained.
            var thrown = CadGlbSceneLoader.LoadGlb(garbage, importer: _ => throw new InvalidDataException("boom"));
            Assert.False(thrown.Loaded);
            Assert.Contains("boom", thrown.Error!);
        }
        finally
        {
            CadTestEnv.TryDelete(dir);
        }
    }

    [Fact]
    public void ResolveGlbPath_HandlesAbsoluteRelativeAndBaseDirectories()
    {
        string dir = CadTestEnv.NewTempDirectory("vp-glb-paths-");
        try
        {
            string glb = WriteTinyGlb(dir);
            string outside = CadTestEnv.NewTempDirectory("vp-glb-base-");
            try
            {
                // Absolute path.
                var absolute = FakeResult(glb, dir);
                Assert.Equal(glb, CadGlbSceneLoader.ResolveGlbPath(absolute));
                var loadedAbs = CadGlbSceneLoader.Load(absolute);
                Assert.True(loadedAbs.Loaded);
                Assert.Equal(glb, loadedAbs.GlbPath);
                Assert.Equal("cell", loadedAbs.SourceName);

                // Relative to the conversion output directory.
                var relativeOutput = FakeResult("model.glb", dir);
                Assert.Equal(glb, CadGlbSceneLoader.ResolveGlbPath(relativeOutput));
                Assert.True(CadGlbSceneLoader.Load(relativeOutput).Loaded);

                // Relative to an explicit base directory (e.g. the project folder).
                var relativeBase = FakeResult("model.glb", Path.Combine(outside, "does-not-exist"));
                Assert.Null(CadGlbSceneLoader.ResolveGlbPath(relativeBase));
                Assert.False(CadGlbSceneLoader.Load(relativeBase).Loaded);
                string baseGlb = WriteTinyGlb(outside, "model.glb");
                Assert.Equal(baseGlb, CadGlbSceneLoader.ResolveGlbPath(relativeBase, outside));
                var loadedFromBase = CadGlbSceneLoader.Load(relativeBase, baseDirectory: outside);
                Assert.True(loadedFromBase.Loaded);
                Assert.Equal(baseGlb, loadedFromBase.GlbPath);

                // Missing file gives a descriptive failure.
                var missing = FakeResult(Path.Combine(dir, "missing.glb"), dir);
                var failed = CadGlbSceneLoader.Load(missing);
                Assert.False(failed.Loaded);
                Assert.Contains("not found", failed.Error!);

                // PlantCadSource provenance: relative path resolved against the metadata directory.
                var source = new PlantCadSource { FileName = "plant.dxf", GlbPath = "model.glb", MetadataPath = Path.Combine(dir, "metadata.json") };
                Assert.Equal(glb, CadGlbSceneLoader.ResolveGlbPath(source));
                var fromSource = CadGlbSceneLoader.Load(source);
                Assert.True(fromSource.Loaded);
                Assert.Equal("plant", fromSource.SourceName);

                var missingSource = new PlantCadSource { FileName = "plant.dxf", GlbPath = Path.Combine(dir, "gone.glb"), MetadataPath = Path.Combine(dir, "metadata.json") };
                Assert.False(CadGlbSceneLoader.Load(missingSource).Loaded);
                Assert.Null(CadGlbSceneLoader.ResolveGlbPath((PlantCadSource?)null));
                Assert.Null(CadGlbSceneLoader.ResolveGlbPath((CadImportResult?)null));
            }
            finally
            {
                CadTestEnv.TryDelete(outside);
            }
        }
        finally
        {
            CadTestEnv.TryDelete(dir);
        }
    }

    // ---------- main editor integration ----------

    [Fact]
    public void MainViewModel_CadImport_LoadsReference_SaveFilters_Toggles_Replaces_AndKeepsPlaybackIndependent()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        string dir = CadTestEnv.NewTempDirectory("vp-cad-ref-");
        string dir2 = CadTestEnv.NewTempDirectory("vp-cad-ref2-");
        try
        {
            string glb1 = WriteTinyGlb(dir);
            var vm = new MainViewModel(new SceneService());
            var cube = vm.SceneService.AddCube("UserCube");
            Assert.False(vm.HasCadReference);
            Assert.DoesNotContain(vm.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);

            // Apply a CAD import to the plant with a real (tiny) GLB → the reference model is loaded into the scene.
            var apply1 = vm.Plant.ApplyCadImport(FakeResult(glb1, dir, "cell.dxf"), CadImportTarget.NewZone(), "CAD Cell");
            Assert.True(vm.HasCadReference);
            var cadRoot = Assert.Single(vm.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);
            Assert.Equal(glb1, cadRoot.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceSourceProperty));
            Assert.Equal("CAD Reference · cell", cadRoot.Name);
            Assert.Contains("CAD reference model loaded", vm.CadReferenceStatus);
            Assert.Contains("2 objects", vm.CadReferenceStatus);
            Assert.Contains("3 triangles", vm.CadReferenceStatus);
            Assert.True(MainViewModel.IsGeneratedSceneRoot(cadRoot));
            Assert.Contains(cadRoot, vm.SceneObjects);
            Assert.True(vm.ToggleCadReferenceCommand.CanExecute(null));

            // Save filter: only the user cube is persisted; the CAD reference root (and its nodes) are generated visuals.
            Assert.Equal(new[] { cube }, vm.SceneRootsForSave().ToArray());
            string projectPath = Path.Combine(dir, "scene.vpproj");
            ProjectService.Save(projectPath, vm.SceneRootsForSave(), vm.SceneService.Animation, null, null, null, null, null, vm.Plant.Plant);
            string savedText = File.ReadAllText(projectPath);
            Assert.Contains("UserCube", savedText);
            Assert.DoesNotContain("CAD Reference", savedText);
            Assert.DoesNotContain("WALLS", savedText);
            Assert.DoesNotContain(CadGlbSceneLoader.CadReferenceMarker, savedText);
            Assert.DoesNotContain("PART_A", savedText);
            using (var doc = System.Text.Json.JsonDocument.Parse(savedText))
                Assert.Equal(1, doc.RootElement.GetProperty("Objects").GetArrayLength());
            Assert.Equal("UserCube", Assert.Single(ProjectService.Load(projectPath)).Name);

            // Visibility toggle: keeps the loaded root, flips Active across the subtree, reports status text.
            var walls = cadRoot.Children[0].Children.Single(c => c.Name == "WALLS");
            var part = cadRoot.Children[0].Children.Single(c => c.Name == "PART_A");
            Assert.True(vm.ShowCadReference);
            vm.ToggleCadReferenceCommand.Execute(null);
            Assert.False(vm.ShowCadReference);
            Assert.All(new[] { cadRoot, walls, part }, o => Assert.False(o.SceneObject.Active));
            Assert.Same(cadRoot, Assert.Single(vm.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject)); // not reloaded
            vm.ToggleCadReferenceCommand.Execute(null);
            Assert.True(vm.ShowCadReference);
            Assert.All(new[] { cadRoot, walls, part }, o => Assert.True(o.SceneObject.Active));

            // A second import (new GLB) replaces the old reference root instead of stacking a duplicate.
            string dirSecond = Path.Combine(dir2, "nested");
            string glb2 = WriteTinyGlb(dirSecond, "model.glb", rootName: "second-drawing", wallName: "SECOND_WALL", partName: "SECOND_PART");
            vm.Plant.ApplyCadImport(FakeResult(glb2, dirSecond, "cell2.dxf"), CadImportTarget.NewZone(), "CAD Cell 2");
            var replaced = Assert.Single(vm.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);
            Assert.NotSame(cadRoot, replaced);
            Assert.DoesNotContain(cadRoot, vm.SceneObjects);
            Assert.Equal(glb2, replaced.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceSourceProperty));
            Assert.Contains("SECOND_WALL", replaced.Children[0].Children.Select(c => c.Name));
            Assert.Equal("CAD Reference · cell2", replaced.Name); // named after the CAD input file
            Assert.Equal(new[] { cube }, vm.SceneRootsForSave().ToArray());

            // Playback recolours generated stations independently; the CAD reference objects stay untouched.
            var scenario = ScenarioV1Json.Load(PlaybackTestData.FixturePath("scenario-inspection-line.json"));
            vm.GenerateScenarioScene(scenario);
            Assert.True(vm.HasCadReference);
            var cadWalls = replaced.Children[0].Children.Single(c => c.Name == "SECOND_WALL");
            var cadAlbedo = cadWalls.SceneObject.Material!.Albedo;
            var cadName = cadWalls.SceneObject.Material.Name;
            SceneObjectViewModel stationBody = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!;
            Assert.False(stationBody.SceneObject.Active); // real mesh replaced the legacy box
            var log = PlaybackTestData.Log(
                PlaybackTestData.EventLine(0, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"processing\""));
            var engine = new PlaybackEngine(log, PlaybackLayout.FromPlant(vm.Plant.Plant!, vm.Plant.Library, scenario));
            var presenter = new PlaybackScenePresenter(vm.SceneService);
            presenter.Enter();
            presenter.ApplyFrame(engine.CurrentFrame);
            Assert.Equal(PlaybackScenePresenter.ProcessingColor, stationBody.SceneObject.Material!.Albedo);
            Assert.All(PlantEquipmentVisuals.FindParts(stationBody), p => Assert.Equal(PlaybackScenePresenter.ProcessingColor, p.SceneObject.Material!.Albedo));
            Assert.Equal(cadAlbedo, cadWalls.SceneObject.Material.Albedo);
            Assert.Equal(cadName, cadWalls.SceneObject.Material.Name);
            Assert.True(cadWalls.SceneObject.Active);
            Assert.Equal(cadAlbedo, replaced.Children[0].Children.Single(c => c.Name == "SECOND_WALL").SceneObject.Material!.Albedo);
            presenter.RestoreAndClear();

            // Missing GLB on import: no crash, no CAD root, status explains, user objects still saved.
            var vm2 = new MainViewModel(new SceneService());
            var cube2 = vm2.SceneService.AddCube("Cube2");
            var applyMissing = vm2.Plant.ApplyCadImport(FakeResult(Path.Combine(dir, "missing.glb"), dir, "gone.dxf"), CadImportTarget.NewZone(), "Gone");
            Assert.False(vm2.HasCadReference);
            Assert.DoesNotContain(vm2.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);
            Assert.Contains("CAD reference model not available", vm2.CadReferenceStatus);
            Assert.Equal(new[] { cube2 }, vm2.SceneRootsForSave().ToArray());
            Assert.True(applyMissing.PlantCreated);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
            CadTestEnv.TryDelete(dir);
            CadTestEnv.TryDelete(dir2);
        }
    }

    [Fact]
    public void ReloadingPersistedPlantCadSource_RestoresCadReference_AndKeepsItOutOfSaves()
    {
        string dir = CadTestEnv.NewTempDirectory("vp-cad-reload-");
        try
        {
            string glb = WriteTinyGlb(dir);
            var vm = new MainViewModel(new SceneService());
            var cube = vm.SceneService.AddCube("UserCube");
            vm.Plant.ApplyCadImport(FakeResult(glb, dir, "cell.dxf"), CadImportTarget.NewZone(), "CAD Cell");
            Assert.True(vm.HasCadReference);
            string projectPath = Path.Combine(dir, "plant.vpproj");
            ProjectService.Save(projectPath, vm.SceneRootsForSave(), vm.SceneService.Animation, null, null, null, null, null, vm.Plant.Plant);

            // "Open project" in a fresh editor: plant loads with persisted CadSource, reference reloads from model.glb.
            var vm2 = new MainViewModel(new SceneService());
            vm2.SceneService.AddCube("UserCube");
            PlantLayout? savedPlant = ProjectService.LoadPlantLayout(projectPath);
            Assert.NotNull(savedPlant?.CadSource);
            vm2.Plant.LoadPlant(savedPlant);

            Assert.True(vm2.HasCadReference);
            var root = Assert.Single(vm2.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);
            Assert.Equal(glb, root.SceneObject.GetCustomProperty<string>(CadGlbSceneLoader.CadReferenceSourceProperty));
            Assert.Equal(new[] { "UserCube" }, vm2.SceneRootsForSave().Select(o => o.Name).ToArray());
            Assert.True(vm2.ToggleCadReferenceCommand.CanExecute(null));

            // Clearing the plant removes the CAD reference root as well.
            vm2.Plant.LoadPlant(null);
            Assert.False(vm2.HasCadReference);
            Assert.DoesNotContain(vm2.SceneObjects, CadGlbSceneLoader.IsCadReferenceObject);
        }
        finally
        {
            CadTestEnv.TryDelete(dir);
        }
    }

    // ---------- real sidecar integration (skips cleanly without venv / ezdxf) ----------

    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string executable, string arguments, int timeoutMs = 120000)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            Arguments = arguments,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true
        };
        using var process = Process.Start(startInfo)!;
        process.StandardInput.Close();
        Task<string> stdout = process.StandardOutput.ReadToEndAsync();
        Task<string> stderr = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(true); } catch (Exception) { }
            return (-999, "", "timeout");
        }
        Task.WaitAll(stdout, stderr);
        return (process.ExitCode, stdout.Result, stderr.Result);
    }

    private const string MakePlanScript = """
        import sys
        import ezdxf

        out = sys.argv[1]
        doc = ezdxf.new("R2018")
        doc.header["$INSUNITS"] = 4
        doc.layers.add("WALLS", color=7)
        msp = doc.modelspace()
        msp.add_lwpolyline([(0, 0), (10000, 0), (10000, 8000), (0, 8000)], close=True, dxfattribs={"layer": "WALLS"})
        msp.add_circle((5000, 4000), radius=800, dxfattribs={"layer": "WALLS"})
        doc.saveas(out)
        """;

    [Fact]
    public async Task RealSidecar_Glb_LoadsAsCadReference_InMillimetreScale()
    {
        string? sidecarDirectory = CadSidecarLocator.ResolveSidecarDirectory();
        if (sidecarDirectory == null) return;
        string? venvPython = CadSidecarLocator.FindVenvPython(sidecarDirectory);
        if (venvPython == null) return;
        (int probeExit, _, _) = RunProcess(venvPython, "-c \"import ezdxf, numpy\"", 30000);
        if (probeExit != 0) return;

        string root = CadTestEnv.NewTempDirectory("vp-cad-glb-it-");
        try
        {
            string dxf = Path.Combine(root, "plan.dxf");
            string script = Path.Combine(root, "make_plan.py");
            File.WriteAllText(script, MakePlanScript);
            (int genExit, _, string genErr) = RunProcess(venvPython, "\"" + script + "\" \"" + dxf + "\"");
            Assert.True(genExit == 0 && File.Exists(dxf), "Could not generate the DXF fixture: " + genErr);

            var options = new CadSidecarOptions { CacheDirectory = Path.Combine(root, "cache"), Timeout = TimeSpan.FromMinutes(2) };
            var service = new CadConversionService(options, environmentReader: _ => null);
            CadImportResult result = await service.ConvertAsync(dxf, "dxf", CadImportPlanner.DefaultDeflection, null, default);
            Assert.True(File.Exists(result.GlbPath), "sidecar did not write model.glb");

            var loaded = CadGlbSceneLoader.Load(result);
            Assert.True(loaded.Loaded, loaded.Error);
            Assert.Equal(result.GlbPath, loaded.GlbPath);
            Assert.NotNull(loaded.Root);
            Assert.True(loaded.MeshObjectCount > 0);
            Assert.True(loaded.TriangleCount > 0);
            Assert.Equal(0.001f, loaded.Root!.SceneObject.Transform.Scale.X, 4);
            // Sidecar GLB: drawing root node ("plan") → layer nodes ("WALLS") with geometry.
            Assert.Contains(loaded.MeshObjects, m => m.SceneObject.Name == "WALLS" || m.Name == "WALLS");
            Assert.Contains(loaded.MeshObjects, m => m.SceneObject.Material != null && m.SceneObject.MeshBlueprint!.Vertices.Length > 0);

            // Plan is 10 m × 8 m: the wrapper's mm → m scale brings it into the scene-metre range.
            Bounds3 bounds = PickingService.GetWorldBounds(loaded.Root)!.Value;
            float width = bounds.Max.X - bounds.Min.X;
            float depth = bounds.Max.Z - bounds.Min.Z;
            Assert.InRange(width, 8f, 12.5f);
            Assert.InRange(depth, 6f, 10.5f);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }
}
