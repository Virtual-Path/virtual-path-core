using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services.Cad;
using Xunit;

namespace VirtualPathCore.Tests;

public class CadSidecarTests
{
    private const string RepresentativeMetadataJson = """
    {
      "schemaVersion": "1.0",
      "generator": "cad-convert 0.1.0",
      "source": { "path": "/tmp/plan.dxf", "fileName": "plan.dxf", "format": "dxf", "sizeBytes": 2048, "sha256": "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa" },
      "sourceUnits": "mm",
      "sourceUnitScaleToMm": 1.0,
      "convertedUnits": "mm",
      "upAxis": "Y",
      "handedness": "right",
      "deflection": 1.0,
      "glb": { "path": "model.glb", "sizeBytes": 4096, "triangleCount": 120, "vertexCount": 200, "nodeCount": 5, "materialCount": 2 },
      "statistics": { "nodes": 5, "meshes": 2, "triangles": 120, "vertices": 200, "layers": 2, "inserts": 1, "entities": 9, "skippedEntities": 1 },
      "bbox": { "min": [0.0, 0.0, -6000.0], "max": [10000.0, 0.0, 0.0] },
      "futureField": { "ignored": true },
      "tree": [
        {
          "id": "root", "name": "plan", "kind": "root", "sourceId": "dxf:modelspace", "className": "DXF", "layer": null,
          "visible": true, "triangleCount": 120, "vertexCount": 200,
          "bbox": { "min": [0.0, 0.0, -6000.0], "max": [10000.0, 0.0, 0.0] },
          "material": null,
          "children": [
            {
              "id": "layer:WALLS", "name": "WALLS", "kind": "layer", "sourceId": "layer:WALLS", "className": "Layer", "layer": "WALLS",
              "visible": true, "triangleCount": 120, "vertexCount": 200,
              "bbox": { "min": [0.0, 0.0, -6000.0], "max": [10000.0, 0.0, 0.0] },
              "material": { "name": "Layer WALLS", "baseColor": "#ffffff", "opacity": 1.0 },
              "annotations": [ { "type": "TEXT", "text": "CNC CELL", "position": [1000.0, 0.0, -4500.0], "heightMm": 250.0 } ],
              "children": [
                {
                  "id": "insert:AB12", "name": "CNC_850", "kind": "placeholder", "sourceId": "insert:AB12", "className": "INSERT", "layer": "EQUIPMENT",
                  "visible": true, "triangleCount": 0, "vertexCount": 0, "bbox": null, "material": null,
                  "insert": {
                    "blockName": "CNC_850", "layer": "EQUIPMENT", "handle": "AB12",
                    "position": [2500.0, 0.0, -3000.0], "rotationDeg": 90.0, "scale": [1.0, 1.0, 1.0],
                    "attributes": { "EQ_TAG": "CNC-01" }
                  },
                  "children": []
                }
              ]
            }
          ]
        }
      ],
      "blockPlaceholders": [
        {
          "nodeId": "insert:AB12", "blockName": "CNC_850", "layer": "EQUIPMENT", "handle": "AB12",
          "position": [2500.0, 0.0, -3000.0], "rotationDeg": 90.0, "scale": [1.0, 1.0, 1.0],
          "attributes": { "EQ_TAG": "CNC-01" }
        }
      ],
      "layers": [
        { "name": "WALLS", "color": "#ffffff", "visible": true, "entityCount": 7, "triangleCount": 120 },
        { "name": "HIDDEN", "color": "#ff0000", "visible": false, "entityCount": 1, "triangleCount": 0 }
      ],
      "warnings": ["1 block INSERT(s) were captured as placeholders and not expanded into geometry."]
    }
    """;

    // ---------- metadata JSON ----------

    [Fact]
    public void MetadataJson_ParsesCamelCaseDocumentIncludingPlaceholdersAndUnknownFields()
    {
        CadMetadata metadata = CadMetadataJson.Parse(RepresentativeMetadataJson);

        Assert.Equal("1.0", metadata.SchemaVersion);
        Assert.Equal("cad-convert 0.1.0", metadata.Generator);
        Assert.Equal("dxf", metadata.Source.Format);
        Assert.Equal("plan.dxf", metadata.Source.FileName);
        Assert.Equal(2048, metadata.Source.SizeBytes);
        Assert.Equal(new string('a', 64), metadata.Source.Sha256);
        Assert.Equal("mm", metadata.ConvertedUnits);
        Assert.Equal("Y", metadata.UpAxis);
        Assert.Equal("right", metadata.Handedness);
        Assert.Equal("model.glb", metadata.Glb.Path);
        Assert.Equal(120, metadata.Statistics.Triangles);
        Assert.Equal(1, metadata.Statistics.Inserts);
        Assert.Equal(1, metadata.Statistics.SkippedEntities);

        Assert.NotNull(metadata.BoundingBox);
        Assert.Equal(new CadVec3(0, 0, -6000), metadata.BoundingBox!.Min);
        Assert.Equal(new CadVec3(10000, 0, 0), metadata.BoundingBox.Max);
        Assert.Equal(new CadVec3(10000, 0, 6000), metadata.BoundingBox.Size);

        CadNode root = Assert.Single(metadata.Tree);
        Assert.Equal("root", root.Id);
        Assert.Equal(CadNodeKinds.Root, root.Kind);
        CadNode walls = Assert.Single(root.Children);
        Assert.Equal(CadNodeKinds.Layer, walls.Kind);
        Assert.NotNull(walls.Material);
        Assert.Equal("#ffffff", walls.Material!.BaseColor);
        CadTextAnnotation annotation = Assert.Single(walls.Annotations);
        Assert.Equal("CNC CELL", annotation.Text);
        Assert.Equal(new CadVec3(1000, 0, -4500), annotation.Position);
        CadNode placeholder = Assert.Single(walls.Children);
        Assert.Equal(CadNodeKinds.Placeholder, placeholder.Kind);
        Assert.NotNull(placeholder.Insert);
        Assert.Equal("CNC_850", placeholder.Insert!.BlockName);
        Assert.Equal(90.0, placeholder.Insert.RotationDeg);
        Assert.Equal(new CadVec3(2500, 0, -3000), placeholder.Insert.Position);
        Assert.Equal(new CadVec3(1, 1, 1), placeholder.Insert.Scale);
        Assert.Equal("CNC-01", placeholder.Insert.Attributes["EQ_TAG"]);

        CadBlockPlaceholder flat = Assert.Single(metadata.BlockPlaceholders);
        Assert.Equal("insert:AB12", flat.NodeId);
        Assert.Equal("CNC_850", flat.BlockName);
        Assert.Equal("EQUIPMENT", flat.Layer);
        Assert.Equal("AB12", flat.Handle);
        Assert.Equal(new CadVec3(2500, 0, -3000), flat.Position);
        Assert.Equal("CNC-01", flat.Attributes["EQ_TAG"]);

        Assert.Equal(2, metadata.Layers.Count);
        Assert.False(metadata.Layers[1].Visible);
        Assert.Single(metadata.Warnings);
        Assert.Empty(CadMetadataJson.Validate(metadata));
        Assert.Equal(3, metadata.EnumerateNodes().Count());
        Assert.Equal("CNC_850", root.Find("insert:AB12")!.Name);
        Assert.Null(root.Find("missing"));
    }

    [Fact]
    public void MetadataJson_SerializesWithExpectedCamelCaseNamesAndRoundTrips()
    {
        CadMetadata original = CadTestEnv.SampleMetadata("dxf", new string('b', 64), "/tmp/plan.dxf", triangles: 42);
        string json = CadMetadataJson.Serialize(original);

        Assert.Contains("\"schemaVersion\"", json);
        Assert.Contains("\"sourceUnits\"", json);
        Assert.Contains("\"convertedUnits\"", json);
        Assert.Contains("\"blockPlaceholders\"", json);
        Assert.Contains("\"sourceId\"", json);
        Assert.Contains("\"triangleCount\"", json);
        Assert.Contains("\"bbox\":", json);
        Assert.DoesNotContain("\"boundingBox\"", json);
        Assert.DoesNotContain("\"BoundingBox\"", json);

        CadMetadata parsed = CadMetadataJson.Parse(json);
        Assert.Equal(original.Statistics.Triangles, parsed.Statistics.Triangles);
        Assert.Equal(original.BoundingBox!.Min, parsed.BoundingBox!.Min);
        Assert.Equal(original.BoundingBox.Max, parsed.BoundingBox.Max);
        Assert.Equal("CNC_850", parsed.BlockPlaceholders[0].BlockName);
        Assert.Equal(90.0, parsed.EnumerateNodes().Single(n => n.Kind == CadNodeKinds.Placeholder).Insert!.RotationDeg);
        Assert.Empty(CadMetadataJson.Validate(parsed));
    }

    [Fact]
    public void MetadataJson_RejectsEmptyNullAndMalformedDocuments()
    {
        Assert.Throws<InvalidDataException>(() => CadMetadataJson.Parse(""));
        Assert.Throws<InvalidDataException>(() => CadMetadataJson.Parse("   "));
        Assert.Throws<InvalidDataException>(() => CadMetadataJson.Parse("null"));
        Assert.Throws<InvalidDataException>(() => CadMetadataJson.Parse("{ not json"));
        Assert.Throws<InvalidDataException>(() => CadMetadataJson.Parse("{\"schemaVersion\": 12, \"tree\": ["));
    }

    [Fact]
    public void CadVec3_IsSerializedAsArrayAndRejectsWrongShapes()
    {
        var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        CadBoundingBox box = JsonSerializer.Deserialize<CadBoundingBox>("{\"min\":[1,2,3],\"max\":[4.5,5.5,6.5]}", options)!;
        Assert.Equal(new CadVec3(1, 2, 3), box.Min);
        Assert.Equal(new CadVec3(4.5, 5.5, 6.5), box.Max);

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CadBoundingBox>("{\"min\":[1,2],\"max\":[4,5,6]}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CadBoundingBox>("{\"min\":\"oops\",\"max\":[4,5,6]}", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CadBoundingBox>("{\"min\":[1,2,\"x\"],\"max\":[4,5,6]}", options));
    }

    [Fact]
    public void MetadataValidation_ReportsSchemaUnitTreeAndPlaceholderProblems()
    {
        CadMetadata Base() => CadTestEnv.SampleMetadata("dxf", new string('c', 64), "/tmp/plan.dxf");

        Assert.Contains(CadMetadataJson.Validate(null), i => i.Contains("null"));

        CadMetadata wrongSchema = Base();
        wrongSchema.SchemaVersion = "2.0";
        Assert.Contains(CadMetadataJson.Validate(wrongSchema), i => i.Contains("schemaVersion"));

        CadMetadata wrongUnits = Base();
        wrongUnits.ConvertedUnits = "m";
        Assert.Contains(CadMetadataJson.Validate(wrongUnits), i => i.Contains("convertedUnits"));

        CadMetadata wrongAxis = Base();
        wrongAxis.UpAxis = "Z";
        Assert.Contains(CadMetadataJson.Validate(wrongAxis), i => i.Contains("upAxis"));

        CadMetadata wrongFormat = Base();
        wrongFormat.Source.Format = "dwg";
        Assert.Contains(CadMetadataJson.Validate(wrongFormat), i => i.Contains("source.format"));

        CadMetadata unsafeGlb = Base();
        unsafeGlb.Glb.Path = "../escape.glb";
        Assert.Contains(CadMetadataJson.Validate(unsafeGlb), i => i.Contains("glb.path"));

        CadMetadata rootGlb = Base();
        rootGlb.Glb.Path = "/abs/model.glb";
        Assert.Contains(CadMetadataJson.Validate(rootGlb), i => i.Contains("glb.path"));

        CadMetadata duplicateIds = Base();
        duplicateIds.Tree[0].Children[1].Id = duplicateIds.Tree[0].Children[0].Id;
        Assert.Contains(CadMetadataJson.Validate(duplicateIds), i => i.Contains("duplicate node id"));

        CadMetadata missingInsert = Base();
        CadNode placeholder = missingInsert.EnumerateNodes().Single(n => n.Kind == CadNodeKinds.Placeholder);
        placeholder.Insert = null;
        Assert.Contains(CadMetadataJson.Validate(missingInsert), i => i.Contains("no insert payload"));

        CadMetadata invertedBox = Base();
        invertedBox.BoundingBox = new CadBoundingBox { Min = new CadVec3(10, 0, 0), Max = new CadVec3(0, 10, 0) };
        Assert.Contains(CadMetadataJson.Validate(invertedBox), i => i.Contains("min must be <= bbox.max"));

        CadMetadata emptyTree = Base();
        emptyTree.Tree.Clear();
        Assert.Contains(CadMetadataJson.Validate(emptyTree), i => i.Contains("at least one root node"));

        CadMetadata namelessPlaceholder = Base();
        namelessPlaceholder.BlockPlaceholders[0].BlockName = "";
        Assert.Contains(CadMetadataJson.Validate(namelessPlaceholder), i => i.Contains("blockName"));
    }

    [Theory]
    [InlineData("model.glb", true)]
    [InlineData("sub/dir/model.glb", true)]
    [InlineData("../model.glb", false)]
    [InlineData("a/../../model.glb", false)]
    [InlineData("/abs/model.glb", false)]
    [InlineData("C:\\abs\\model.glb", false)]
    [InlineData("https://example.com/model.glb", false)]
    [InlineData("", false)]
    public void SafeRelativePath_RejectsEscapesAndAbsolutePaths(string path, bool expected)
    {
        Assert.Equal(expected, CadMetadataJson.IsSafeRelativePath(path));
    }

    // ---------- progress event parsing ----------

    [Fact]
    public void TryParseEvent_ParsesNdjsonProgressAndIgnoresNonEvents()
    {
        Assert.True(CadSidecarRunner.TryParseEvent(
            "{\"stage\":\"parse\",\"progress\":0.25,\"message\":\"Scanning\",\"elapsedMs\":42,\"extra\":1}",
            out CadConversionProgress? evt));
        Assert.NotNull(evt);
        Assert.Equal("parse", evt!.Stage);
        Assert.Equal(0.25, evt.Progress);
        Assert.Equal("Scanning", evt.Message);
        Assert.Equal(42, evt.ElapsedMs);

        Assert.True(CadSidecarRunner.TryParseEvent(
            "{\"stage\":\"error\",\"progress\":2.5,\"error\":\"boom\",\"code\":\"bad\",\"hint\":\"fix it\"}",
            out CadConversionProgress? errorEvt));
        Assert.Equal("error", errorEvt!.Stage);
        Assert.Equal(1.0, errorEvt.Progress); // clamped
        Assert.Equal("boom", errorEvt.Error);
        Assert.Equal("bad", errorEvt.Code);
        Assert.Equal("fix it", errorEvt.Hint);

        Assert.False(CadSidecarRunner.TryParseEvent("plain log line", out _));
        Assert.False(CadSidecarRunner.TryParseEvent("[1,2,3]", out _));
        Assert.False(CadSidecarRunner.TryParseEvent("{\"progress\":0.5}", out _));
        Assert.False(CadSidecarRunner.TryParseEvent("{\"stage\":42}", out _));
        Assert.False(CadSidecarRunner.TryParseEvent("{ broken json", out _));
    }

    // ---------- command line / locator ----------

    [Fact]
    public void CommandLineSplit_HonoursDoubleQuotesAndWhitespace()
    {
        Assert.Equal(
            new[] { @"C:\Program Files\Python312\python.exe", "-m", "cad_convert" },
            CadCommandLine.Split("\"C:\\Program Files\\Python312\\python.exe\"   -m cad_convert"));
        Assert.Equal(new[] { "py", "-3" }, CadCommandLine.Split("py -3"));
        Assert.Equal(new[] { "only" }, CadCommandLine.Split("  only  "));
        Assert.Empty(CadCommandLine.Split(""));
        Assert.Empty(CadCommandLine.Split("   "));
    }

    [Fact]
    public void ExecutableResolver_ResolvesAbsolutePathsAndReportsMissingFiles()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string exe = Path.Combine(root, "fake-tool.exe");
            File.WriteAllText(exe, "not really an executable");
            Assert.Equal(Path.GetFullPath(exe), CadExecutableResolver.Resolve(exe));
            Assert.Null(CadExecutableResolver.Resolve(Path.Combine(root, "missing-tool.exe")));
            Assert.Null(CadExecutableResolver.Resolve(""));
            if (OperatingSystem.IsWindows())
                Assert.Equal(Path.GetFullPath(exe), CadExecutableResolver.Resolve(Path.Combine(root, "fake-tool")));
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public void SidecarLocator_FindsToolsCadConvertUpwardFromNestedRoots()
    {
        string root = CadTestEnv.NewTempDirectory();
        string isolated = CadTestEnv.NewTempDirectory();
        try
        {
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            string nested = Path.Combine(root, "src", "a", "b", "c");
            Directory.CreateDirectory(nested);
            string empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(empty);

            Assert.True(CadSidecarLocator.IsSidecarDirectory(sidecar));
            Assert.Equal(Path.GetFullPath(sidecar), CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { nested }, environmentReader: _ => null));
            Assert.Equal(Path.GetFullPath(sidecar), CadSidecarLocator.ResolveSidecarDirectory(explicitDirectory: sidecar, environmentReader: _ => null));
            Assert.Equal(Path.GetFullPath(sidecar), CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { sidecar }, environmentReader: _ => null));

            // Searching upward from a directory inside the project also finds tools/cad-convert.
            Assert.Equal(Path.GetFullPath(sidecar), CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { empty }, environmentReader: _ => null));

            // An explicit directory that is not a sidecar is not silently replaced by a search.
            Assert.Null(CadSidecarLocator.ResolveSidecarDirectory(explicitDirectory: empty, searchRoots: new[] { root }, environmentReader: _ => null));

            // Nothing to find when neither the roots nor the environment point at a sidecar.
            Assert.Null(CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { isolated }, environmentReader: _ => null));

            // Environment override via the reader.
            Assert.Equal(Path.GetFullPath(sidecar), CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { isolated }, environmentReader: name => name == CadSidecarOptions.EnvSidecarDirectory ? sidecar : null));
            Assert.Null(CadSidecarLocator.ResolveSidecarDirectory(searchRoots: new[] { isolated }, environmentReader: name => name == CadSidecarOptions.EnvSidecarDirectory ? empty : null));
        }
        finally
        {
            CadTestEnv.TryDelete(root);
            CadTestEnv.TryDelete(isolated);
        }
    }

    [Fact]
    public void SidecarLocator_FindVenvPython_DetectsVirtualEnvironmentInterpreter()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            Assert.Null(CadSidecarLocator.FindVenvPython(root));
            string venvRelative = OperatingSystem.IsWindows() ? Path.Combine(".venv", "Scripts", "python.exe") : Path.Combine(".venv", "bin", "python");
            string python = Path.Combine(root, venvRelative);
            Directory.CreateDirectory(Path.GetDirectoryName(python)!);
            File.WriteAllText(python, "fake python");
            Assert.Equal(Path.GetFullPath(python), CadSidecarLocator.FindVenvPython(root));
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    // ---------- runner resolution ----------

    private static Func<string, string?> MapLocator(params (string Name, string Path)[] entries)
    {
        var map = entries.ToDictionary(e => e.Name, e => e.Path, StringComparer.OrdinalIgnoreCase);
        return name => map.TryGetValue(name, out string? path) ? path : null;
    }

    [Fact]
    public void Resolve_UsesVenvInsideSidecarDirectoryAndBuildsFullInvocation()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            string venvPython = Path.Combine(sidecar, OperatingSystem.IsWindows() ? Path.Combine(".venv", "Scripts", "python.exe") : Path.Combine(".venv", "bin", "python"));
            Directory.CreateDirectory(Path.GetDirectoryName(venvPython)!);
            File.WriteAllText(venvPython, "fake python");

            var runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar },
                processFactory: new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess()),
                executableLocator: _ => null,
                environmentReader: _ => null);

            CadSidecarAvailability availability = runner.Resolve();
            Assert.True(availability.Available, availability.Problem);
            Assert.True(availability.UsesVenv);
            Assert.False(availability.FromCommandOverride);
            Assert.Equal(Path.GetFullPath(venvPython), availability.Executable);
            Assert.Equal(new[] { "-m", "cad_convert" }, availability.Arguments);
            Assert.Equal(Path.GetFullPath(sidecar), availability.SidecarDirectory);
            Assert.Equal(Path.GetFullPath(sidecar), availability.WorkingDirectory);

            string input = Path.Combine(root, "plan.dxf");
            File.WriteAllText(input, "dxf");
            string output = Path.Combine(root, "out");
            CadSidecarInvocation invocation = runner.BuildInvocation(input, output, "DXF", 0.25);
            Assert.Equal(Path.GetFullPath(venvPython), invocation.Executable);
            Assert.Equal(
                new[]
                {
                    "-m", "cad_convert",
                    "--input", Path.GetFullPath(input),
                    "--output", Path.GetFullPath(output),
                    "--format", "dxf",
                    "--deflection", "0.25",
                    "--json-progress"
                },
                invocation.Arguments);
            Assert.Equal("utf-8", invocation.Environment["PYTHONIOENCODING"]);
            Assert.Equal("1", invocation.Environment["PYTHONUNBUFFERED"]);
            Assert.Contains(Path.GetFullPath(sidecar), invocation.Environment["PYTHONPATH"]);
            Assert.Equal(Path.GetFullPath(sidecar), invocation.WorkingDirectory);
            Assert.Contains("--deflection 0.25", invocation.ToString());
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public void Resolve_WithoutVenv_UsesConfiguredPythonWithLeadingArguments()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            var runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar, PythonExecutable = "\"C:\\Custom Python\\python.exe\" -I -3" },
                processFactory: new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess()),
                executableLocator: MapLocator(("C:\\Custom Python\\python.exe", "C:\\Custom Python\\python.exe")),
                environmentReader: _ => null);

            CadSidecarAvailability availability = runner.Resolve();
            Assert.True(availability.Available, availability.Problem);
            Assert.False(availability.UsesVenv);
            Assert.Equal("C:\\Custom Python\\python.exe", availability.Executable);
            Assert.Equal(new[] { "-I", "-3", "-m", "cad_convert" }, availability.Arguments);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public void Resolve_EnvCommandOverride_TakesPrecedenceOverSidecarDirectory()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            var env = new Dictionary<string, string?>
            {
                [CadSidecarOptions.EnvSidecarCommand] = "\"C:\\Tools\\py\\python.exe\" -m cad_convert --verbose"
            };
            var runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar },
                processFactory: new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess()),
                executableLocator: MapLocator(("C:\\Tools\\py\\python.exe", "C:\\Tools\\py\\python.exe")),
                environmentReader: name => env.TryGetValue(name, out string? value) ? value : null);

            CadSidecarAvailability availability = runner.Resolve();
            Assert.True(availability.Available, availability.Problem);
            Assert.True(availability.FromCommandOverride);
            Assert.Equal("C:\\Tools\\py\\python.exe", availability.Executable);
            Assert.Equal(new[] { "-m", "cad_convert", "--verbose" }, availability.Arguments);
            Assert.Equal(Path.GetFullPath(sidecar), availability.SidecarDirectory);

            // An explicit option wins over the environment variable.
            runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarCommand = "other-sidecar run" },
                processFactory: new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess()),
                executableLocator: MapLocator(("other-sidecar", "/opt/other-sidecar")),
                environmentReader: name => env.TryGetValue(name, out string? value) ? value : null);
            CadSidecarAvailability second = runner.Resolve();
            Assert.True(second.Available, second.Problem);
            Assert.Equal("/opt/other-sidecar", second.Executable);
            Assert.Equal(new[] { "run" }, second.Arguments);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public void Resolve_MissingSidecarAndMissingPython_ReportActionableProblems()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string empty = Path.Combine(root, "empty");
            Directory.CreateDirectory(empty);
            var factory = new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess());

            // Explicit directory that has no package -> sidecar not found.
            var runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = empty },
                processFactory: factory,
                executableLocator: MapLocator(("python3", "/usr/bin/python3"), ("python", "/usr/bin/python")),
                environmentReader: _ => null);
            CadSidecarAvailability missing = runner.Resolve();
            Assert.False(missing.Available);
            Assert.Contains("CAD sidecar not found", missing.Problem);
            Assert.Contains("docs/cad-import.md", missing.Hint);
            Assert.Contains(CadSidecarOptions.EnvSidecarCommand, missing.Hint);

            CadSidecarNotFoundException ex = Assert.Throws<CadSidecarNotFoundException>(() => runner.BuildInvocation(Path.Combine(root, "a.dxf"), Path.Combine(root, "out")));
            Assert.Equal("sidecar_not_found", ex.Code);
            Assert.Contains("CAD sidecar not found", ex.Message);
            Assert.Contains("docs/cad-import.md", ex.Message);

            // Sidecar directory present, but no venv and no Python on PATH.
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            var noPython = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar },
                processFactory: factory,
                executableLocator: _ => null,
                environmentReader: _ => null);
            CadSidecarAvailability noPythonAvailability = noPython.Resolve();
            Assert.False(noPythonAvailability.Available);
            Assert.Contains("Python 3 interpreter not found", noPythonAvailability.Problem);
            Assert.Contains("docs/cad-import.md", noPythonAvailability.Hint);

            // Configured Python missing.
            var badPython = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar, PythonExecutable = "no-such-python" },
                processFactory: factory,
                executableLocator: _ => null,
                environmentReader: _ => null);
            CadSidecarAvailability badPythonAvailability = badPython.Resolve();
            Assert.False(badPythonAvailability.Available);
            Assert.Contains("no-such-python", badPythonAvailability.Problem);

            // Missing command override executable.
            var badCommand = new CadSidecarRunner(
                new CadSidecarOptions { SidecarCommand = "no-such-converter -m cad_convert" },
                processFactory: factory,
                executableLocator: _ => null,
                environmentReader: _ => null);
            CadSidecarAvailability badCommandAvailability = badCommand.Resolve();
            Assert.False(badCommandAvailability.Available);
            Assert.Contains("no-such-converter", badCommandAvailability.Problem);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public void BuildInvocation_ValidatesFormatAndDeflection()
    {
        string root = CadTestEnv.NewTempDirectory();
        try
        {
            string sidecar = CadTestEnv.CreateSidecarDirectory(root);
            var runner = new CadSidecarRunner(
                new CadSidecarOptions { SidecarDirectory = sidecar, Deflection = 2.5 },
                processFactory: new FakeCadSidecarFactory(_ => new FakeCadSidecarProcess()),
                executableLocator: MapLocator(("python3", "/usr/bin/python3")),
                environmentReader: _ => null);

            string input = Path.Combine(root, "in.step");
            File.WriteAllText(input, "step");
            string output = Path.Combine(root, "out");

            Assert.Equal("auto", CadSidecarRunner.NormalizeFormat(null));
            Assert.Equal("step", CadSidecarRunner.NormalizeFormat(" STEP "));
            Assert.Throws<ArgumentException>(() => CadSidecarRunner.NormalizeFormat("iges"));
            Assert.Throws<ArgumentException>(() => runner.BuildInvocation(input, output, "iges"));
            Assert.Throws<ArgumentOutOfRangeException>(() => runner.BuildInvocation(input, output, "auto", 0));
            Assert.Throws<ArgumentOutOfRangeException>(() => runner.BuildInvocation(input, output, "auto", -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => runner.BuildInvocation(input, output, "auto", double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => runner.BuildInvocation(input, output, "auto", 5000));
            Assert.Throws<ArgumentException>(() => runner.BuildInvocation("", output));

            CadSidecarInvocation invocation = runner.BuildInvocation(input, output, "auto");
            Assert.Contains("--deflection", invocation.Arguments);
            Assert.Equal("2.5", invocation.Arguments[invocation.Arguments.ToList().IndexOf("--deflection") + 1]);
            Assert.Equal("auto", invocation.Arguments[invocation.Arguments.ToList().IndexOf("--format") + 1]);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    // ---------- runner execution with the fake process ----------

    private static (CadSidecarRunner Runner, FakeCadSidecarFactory Factory, string Root, string Input) CreateRunner(
        Func<CadSidecarInvocation, FakeCadSidecarProcess> script,
        Action<CadSidecarOptions>? configure = null)
    {
        string root = CadTestEnv.NewTempDirectory();
        string sidecar = CadTestEnv.CreateSidecarDirectory(root);
        string input = Path.Combine(root, "input.dat");
        File.WriteAllText(input, "input-bytes");
        var options = new CadSidecarOptions
        {
            SidecarCommand = "fake-sidecar -m cad_convert",
            SidecarDirectory = sidecar,
            Timeout = TimeSpan.FromSeconds(30)
        };
        configure?.Invoke(options);
        var factory = new FakeCadSidecarFactory(script);
        var runner = new CadSidecarRunner(
            options,
            factory,
            executableLocator: MapLocator(("fake-sidecar", "/fake/fake-sidecar.exe")),
            environmentReader: name => name == "PYTHONPATH" ? "/existing/pythonpath" : null);
        return (runner, factory, root, input);
    }

    [Fact]
    public async Task RunAsync_Success_StreamsProgressCapturesStderrAndReturnsOutputs()
    {
        var (runner, factory, root, input) = CreateRunner(inv =>
        {
            var process = FakeCadScripts.Success(inv);
            Action<FakeCadSidecarProcess> original = process.OnStart!;
            process.OnStart = p =>
            {
                p.EmitError("python warning on stderr");
                original(p);
            };
            return process;
        });
        try
        {
            string output = Path.Combine(root, "out");
            var progress = new CollectingProgress();
            CadSidecarRunResult result = await runner.RunAsync(input, output, "auto", null, progress);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal(Path.Combine(output, "model.glb"), result.GlbPath);
            Assert.Equal(Path.Combine(output, "metadata.json"), result.MetadataPath);
            Assert.True(File.Exists(result.GlbPath));
            Assert.True(File.Exists(result.MetadataPath));
            Assert.Contains("python warning on stderr", result.Stderr);
            Assert.True(result.Elapsed >= TimeSpan.Zero);
            Assert.Equal(1, factory.CallCount);
            Assert.True(factory.Processes[0].Killed == false);
            Assert.True(factory.Processes[0].StartCalled);

            CadSidecarInvocation invocation = factory.Invocations[0];
            Assert.Equal("/fake/fake-sidecar.exe", invocation.Executable);
            Assert.Equal("fake-sidecar", Path.GetFileNameWithoutExtension(invocation.Executable));
            Assert.Equal(
                new[]
                {
                    "-m", "cad_convert",
                    "--input", Path.GetFullPath(input),
                    "--output", Path.GetFullPath(output),
                    "--format", "auto",
                    "--deflection", "1",
                    "--json-progress"
                },
                invocation.Arguments);
            Assert.EndsWith(Path.PathSeparator + "/existing/pythonpath", invocation.Environment["PYTHONPATH"]);
            Assert.Contains("cad-convert", invocation.Environment["PYTHONPATH"]);
            Assert.NotNull(factory.Processes[0].OnStart);

            Assert.Equal(new[] { "detect", "parse", "convert", "export", "done" }, progress.Events.Select(e => e.Stage).ToArray());
            Assert.Equal(0.05, progress.Events[0].Progress);
            Assert.Equal("Format: dxf", progress.Events[0].Message);
            Assert.Equal(1.0, progress.Events[^1].Progress);
            Assert.Equal("Conversion complete", progress.Events[^1].Message);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_NonJsonStdoutLines_DoNotBreakProgressParsing()
    {
        var (runner, _, root, input) = CreateRunner(inv =>
        {
            var process = FakeCadScripts.Success(inv);
            Action<FakeCadSidecarProcess> original = process.OnStart!;
            process.OnStart = p =>
            {
                p.Emit("Open CASCADE STEP translator: some diagnostic");
                original(p);
                p.Emit("{\"stage\":\"note\",\"progress\":0.99,\"message\":\"extra\"}");
            };
            return process;
        });
        try
        {
            var progress = new CollectingProgress();
            CadSidecarRunResult result = await runner.RunAsync(input, Path.Combine(root, "out"), "dxf", null, progress);
            Assert.Equal(0, result.ExitCode);
            Assert.Contains(result.StdoutLines, l => l.StartsWith("Open CASCADE", StringComparison.Ordinal));
            Assert.Equal(new[] { "detect", "parse", "convert", "export", "done", "note" }, progress.Events.Select(e => e.Stage).ToArray());
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_NonZeroExit_ThrowsFailedExceptionWithErrorLineStderrAndExitCode()
    {
        var (runner, _, root, input) = CreateRunner(_ =>
            FakeCadScripts.Failure(
                "DXF converter dependency missing — pip install -r requirements.txt (ezdxf)",
                code: "dependency_missing",
                hint: "pip install -r requirements.txt",
                stderr: "Traceback (most recent call last):\nModuleNotFoundError: No module named 'ezdxf'",
                exitCode: 1));
        try
        {
            var progress = new CollectingProgress();
            CadSidecarFailedException ex = await Assert.ThrowsAsync<CadSidecarFailedException>(
                () => runner.RunAsync(input, Path.Combine(root, "out"), "dxf", null, progress));

            Assert.Equal("sidecar_failed", ex.Code);
            Assert.Equal(1, ex.ExitCode);
            Assert.Equal("dependency_missing", ex.ErrorCode);
            Assert.Contains("dependency missing", ex.ErrorLine);
            Assert.Contains("ModuleNotFoundError", ex.Stderr);
            Assert.Contains("exit code 1", ex.Message);
            Assert.Contains("pip install -r requirements.txt", ex.Message);
            Assert.Contains("DXF converter dependency missing", ex.Message);
            Assert.Contains(progress.Events, e => e.Stage == "error" && e.Code == "dependency_missing" && e.Hint == "pip install -r requirements.txt");
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_NonZeroExitWithoutJsonErrorLine_FallsBackToStderrSummary()
    {
        var (runner, _, root, input) = CreateRunner(_ =>
        {
            var process = new FakeCadSidecarProcess { ExitCodeToReturn = 7 };
            process.OnStart = p =>
            {
                p.Emit("some non-json noise");
                p.EmitError("first stderr line");
                p.EmitError("fatal: converter crashed");
            };
            return process;
        });
        try
        {
            CadSidecarFailedException ex = await Assert.ThrowsAsync<CadSidecarFailedException>(
                () => runner.RunAsync(input, Path.Combine(root, "out")));
            Assert.Equal(7, ex.ExitCode);
            Assert.Null(ex.ErrorLine);
            Assert.Null(ex.ErrorCode);
            Assert.Contains("fatal: converter crashed", ex.Message);
            Assert.Contains("first stderr line", ex.Stderr);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_ErrorEventWithZeroExitCode_IsTreatedAsFailure()
    {
        var (runner, _, root, input) = CreateRunner(_ =>
        {
            var process = new FakeCadSidecarProcess { ExitCodeToReturn = 0 };
            process.OnStart = p => p.Emit("{\"stage\":\"error\",\"progress\":0.5,\"error\":\"something went wrong\",\"code\":\"weird\"}");
            return process;
        });
        try
        {
            CadSidecarFailedException ex = await Assert.ThrowsAsync<CadSidecarFailedException>(
                () => runner.RunAsync(input, Path.Combine(root, "out")));
            Assert.Contains("something went wrong", ex.Message);
            Assert.Equal("weird", ex.ErrorCode);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_Cancellation_KillsProcessAndThrowsOperationCanceled()
    {
        var (runner, factory, root, input) = CreateRunner(_ =>
        {
            var process = new FakeCadSidecarProcess { BlockUntilKilled = true };
            process.OnStart = p => p.Emit("{\"stage\":\"parse\",\"progress\":0.2,\"message\":\"Parsing\"}");
            return process;
        });
        try
        {
            var progress = new CollectingProgress();
            using var cts = new CancellationTokenSource();
            Task<CadSidecarRunResult> task = runner.RunAsync(input, Path.Combine(root, "out"), "dxf", null, progress, cts.Token);
            await progress.WaitForStageAsync("parse", TimeSpan.FromSeconds(5));
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
            Assert.True(factory.Processes[0].Killed);
            Assert.True(factory.Processes[0].Disposed);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_Timeout_KillsProcessAndThrowsTimeoutExceptionWithStderr()
    {
        var (runner, factory, root, input) = CreateRunner(
            _ =>
            {
                var process = new FakeCadSidecarProcess { BlockUntilKilled = true };
                process.OnStart = p =>
                {
                    p.Emit("{\"stage\":\"parse\",\"progress\":0.2}");
                    p.EmitError("still working...");
                };
                return process;
            },
            options => options.Timeout = TimeSpan.FromMilliseconds(250));
        try
        {
            CadSidecarTimeoutException ex = await Assert.ThrowsAsync<CadSidecarTimeoutException>(
                () => runner.RunAsync(input, Path.Combine(root, "out")));
            Assert.Equal("sidecar_timeout", ex.Code);
            Assert.Equal(TimeSpan.FromMilliseconds(250), ex.Timeout);
            Assert.Contains("timed out", ex.Message);
            Assert.Contains("still working", ex.Stderr);
            Assert.True(factory.Processes[0].Killed);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_WhenStartThrows_ThrowsNotFoundExceptionWithHint()
    {
        var (runner, _, root, input) = CreateRunner(_ => new FakeCadSidecarProcess { ThrowOnStart = true });
        try
        {
            CadSidecarNotFoundException ex = await Assert.ThrowsAsync<CadSidecarNotFoundException>(
                () => runner.RunAsync(input, Path.Combine(root, "out")));
            Assert.Contains("Failed to start CAD sidecar", ex.Message);
            Assert.Contains("docs/cad-import.md", ex.Message);
            Assert.Equal("sidecar_not_found", ex.Code);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }

    [Fact]
    public async Task RunAsync_AlreadyCancelledToken_DoesNotStartProcess()
    {
        var (runner, factory, root, input) = CreateRunner(inv => FakeCadScripts.Success(inv));
        try
        {
            using var cts = new CancellationTokenSource();
            cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => runner.RunAsync(input, Path.Combine(root, "out"), "dxf", null, null, cts.Token));
            Assert.Equal(0, factory.CallCount);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }
}
