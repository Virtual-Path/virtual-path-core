using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Silk.NET.Maths;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// UI-free tests for the CAD import planner and the import wizard view model (M1b UI): format
/// detection, request validation, target resolution, structured error cards, progress / cancel /
/// success state machine and applying the import to the plant as one undoable step.
/// </summary>
public class CadImportWizardTests
{
    private static PlantEditorViewModel NewEditor(out UndoRedoManager undo, PlantLayout? plant = null)
    {
        undo = new UndoRedoManager { RecordingEnabled = true };
        return new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo, plant);
    }

    private static (string Path, string Dir) TempCadFile(string name)
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-cad-wizard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name);
        File.WriteAllText(path, "0\nSECTION\n2\nENTITIES\n0\nENDSEC\n0\nEOF\n");
        return (path, dir);
    }

    private static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    private static CadImportResult SampleDxfResult(string inputPath) => CadSynthetic.Dxf(
        inputPath,
        new[]
        {
            ("CNC_VMC850", new CadVec3(2500, 0, -3000), 90.0, (Dictionary<string, string>?)null),
            ("CONVEYOR", new CadVec3(6500, 0, -3000), 0.0, null)
        },
        warnings: new[] { "assumed millimetres", "skipped DIMENSION" });

    // ---------- planner ----------

    [Theory]
    [InlineData("plan.dxf", "dxf")]
    [InlineData("PLAN.DXF", "dxf")]
    [InlineData("plan.dwg", "dwg")]
    [InlineData("cell.step", "step")]
    [InlineData("cell.STP", "step")]
    [InlineData("hall.ifc", "ifc")]
    [InlineData("model.iges", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void DetectFormat_FromExtension(string? path, string expected)
        => Assert.Equal(expected, CadImportPlanner.DetectFormat(path));

    [Fact]
    public void DetectFormat_And_PickerPatterns_CoverSupportedTypes()
    {
        Assert.True(CadImportPlanner.IsRecognizedExtension("a.dxf"));
        Assert.True(CadImportPlanner.IsRecognizedExtension("a.dwg"));
        Assert.True(CadImportPlanner.IsRecognizedExtension("a.step"));
        Assert.True(CadImportPlanner.IsRecognizedExtension("a.stp"));
        Assert.True(CadImportPlanner.IsRecognizedExtension("a.ifc"));
        Assert.False(CadImportPlanner.IsRecognizedExtension("a.iges"));
        Assert.Equal(new[] { "*.dxf", "*.dwg", "*.step", "*.stp", "*.ifc" }, CadImportPlanner.FilePickerPatterns);

        Assert.Equal("DXF", CadImportPlanner.DescribeDetectedFormat("dxf"));
        Assert.Equal("STEP", CadImportPlanner.DescribeDetectedFormat("step"));
        Assert.Equal("IFC", CadImportPlanner.DescribeDetectedFormat("ifc"));
        string dwg = CadImportPlanner.DescribeDetectedFormat("dwg");
        Assert.Contains("DWG", dwg);
        Assert.Contains("DXF", dwg);
        Assert.Contains("Unknown", CadImportPlanner.DescribeDetectedFormat(""));
    }

    [Theory]
    [InlineData("1.0", 1.0, true)]
    [InlineData("2.5", 2.5, true)]
    [InlineData("0.001", 0.001, true)]
    [InlineData("1000", 1000, true)]
    [InlineData("  ", 1.0, true)]
    [InlineData("0", 0, false)]
    [InlineData("-1", 0, false)]
    [InlineData("1000.1", 0, false)]
    [InlineData("abc", 0, false)]
    [InlineData("NaN", 0, false)]
    [InlineData("Infinity", 0, false)]
    public void TryParseDeflection_ValidatesRangeAndNumbers(string text, double expected, bool ok)
    {
        Assert.Equal(ok, CadImportPlanner.TryParseDeflection(text, out double value));
        if (ok) Assert.Equal(expected, value, 6);
    }

    [Fact]
    public void TryBuildPlan_NewZone_DerivesZoneAndLineNames()
    {
        var (path, dir) = TempCadFile("plant_alpha.dxf");
        try
        {
            bool ok = CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Format = "auto", Deflection = 1.0, Target = CadImportTarget.NewZone() },
                null, out CadImportPlan plan, out var issues);

            Assert.True(ok);
            Assert.Empty(issues);
            Assert.Equal(Path.GetFullPath(path), plan.InputPath);
            Assert.Equal("dxf", plan.DetectedFormat);
            Assert.Equal("auto", plan.Format);
            Assert.Equal("plant_alpha", plan.ImportName);
            Assert.Equal("plant_alpha", plan.ZoneName);
            Assert.Equal("CAD Import", plan.LineName);
            Assert.Equal(CadImportTargetKind.NewZone, plan.TargetKind);
            Assert.Null(plan.TargetZoneId);

            // Explicit name overrides the file stem.
            Assert.True(CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Target = CadImportTarget.NewZone(), Name = "  Cell A  " },
                null, out CadImportPlan named, out _));
            Assert.Equal("Cell A", named.ImportName);
            Assert.Equal("Cell A", named.ZoneName);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void TryBuildPlan_ExistingZone_UsesZoneNameAndImportNameForTheNewLine()
    {
        PlantLayout plant = PlantLayout.Create("Hall", "plant_hall");
        PlantZone zone = plant.AddZone("Machining");
        var (path, dir) = TempCadFile("cell.dxf");
        try
        {
            bool ok = CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Target = CadImportTarget.ExistingZone(zone.Id), Name = "VMC line" },
                plant, out CadImportPlan plan, out var issues);

            Assert.True(ok);
            Assert.Empty(issues);
            Assert.Equal(CadImportTargetKind.ExistingZone, plan.TargetKind);
            Assert.Equal(zone.Id, plan.TargetZoneId);
            Assert.Equal("Machining", plan.ZoneName);
            Assert.Equal("VMC line", plan.LineName);

            // Default name from the file stem.
            Assert.True(CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Target = CadImportTarget.ExistingZone(zone.Id) },
                plant, out CadImportPlan stem, out _));
            Assert.Equal("cell", stem.LineName);

            // Missing zone is rejected.
            Assert.False(CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Target = CadImportTarget.ExistingZone("zone_404") },
                plant, out _, out var missing));
            Assert.Contains(missing, i => i.Code == "zone_missing" && i.Message.Contains("zone_404"));

            // Also rejected when there is no plant at all.
            Assert.False(CadImportPlanner.TryBuildPlan(
                new CadImportRequest { InputPath = path, Target = CadImportTarget.ExistingZone(zone.Id) },
                null, out _, out var noPlant));
            Assert.Contains(noPlant, i => i.Code == "zone_missing");
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void TryBuildPlan_ReportsValidationIssues()
    {
        var (dxfPath, dir) = TempCadFile("valid.dxf");
        try
        {
            // Null request.
            Assert.False(CadImportPlanner.TryBuildPlan(null, null, out _, out var nullIssues));
            Assert.Contains(nullIssues, i => i.Code == "input_required");

            // Empty path.
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = "  " }, null, out _, out var empty));
            Assert.Contains(empty, i => i.Code == "input_required");

            // Missing file.
            string missingPath = Path.Combine(dir, "missing.dxf");
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = missingPath }, null, out _, out var missing));
            Assert.Contains(missing, i => i.Code == "input_missing");

            // DWG is rejected with an export-as-DXF hint.
            string dwgPath = Path.Combine(dir, "drawing.dwg");
            File.WriteAllText(dwgPath, "dwg");
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = dwgPath }, null, out _, out var dwg));
            var dwgIssue = Assert.Single(dwg, i => i.Code == "unsupported_format");
            Assert.Contains("DXF", dwgIssue.Message);

            // Unsupported extension.
            string igesPath = Path.Combine(dir, "part.iges");
            File.WriteAllText(igesPath, "iges");
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = igesPath }, null, out _, out var ext));
            Assert.Contains(ext, i => i.Code == "input_unsupported");

            // Invalid format.
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = dxfPath, Format = "iges" }, null, out _, out var format));
            Assert.Contains(format, i => i.Code == "format_invalid");

            // Invalid deflection values.
            foreach (double bad in new[] { 0.0, -1.0, 1000.5, double.NaN, double.PositiveInfinity })
            {
                Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = dxfPath, Deflection = bad }, null, out _, out var defl));
                Assert.Contains(defl, i => i.Code == "deflection_invalid");
            }

            // Too-long name.
            Assert.False(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = dxfPath, Name = new string('x', 129) }, null, out _, out var name));
            Assert.Contains(name, i => i.Code == "name_too_long");

            // Valid baseline.
            Assert.True(CadImportPlanner.TryBuildPlan(new CadImportRequest { InputPath = dxfPath, Format = "DXF", Deflection = 1000.0 }, null, out CadImportPlan plan, out var ok));
            Assert.Empty(ok);
            Assert.Equal("dxf", plan.Format);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public void BuildTargetOptions_ListsNewZoneThenZones_AndSelectsPreferredZone()
    {
        var empty = CadImportPlanner.BuildTargetOptions(null, "zone_1");
        Assert.Equal("New zone", Assert.Single(empty).Label);
        Assert.True(empty[0].IsNewZone);
        Assert.Same(empty[0], CadImportPlanner.SelectDefaultTarget(empty, "zone_1"));

        PlantLayout plant = PlantLayout.Create("Hall", "plant_hall");
        PlantZone z1 = plant.AddZone("Hall A");
        PlantZone z2 = plant.AddZone("Hall B");
        var options = CadImportPlanner.BuildTargetOptions(plant, z2.Id);
        Assert.Equal(3, options.Count);
        Assert.Equal("New zone", options[0].Label);
        Assert.Equal("Zone: Hall A", options[1].Label);
        Assert.Equal("Zone: Hall B", options[2].Label);
        Assert.Equal(z1.Id, options[1].ZoneId);
        Assert.False(options[1].IsNewZone);
        Assert.Equal(CadImportTargetKind.ExistingZone, options[2].Target.Kind);

        Assert.Equal(options[2], CadImportPlanner.SelectDefaultTarget(options, z2.Id));
        Assert.Equal(options[1], CadImportPlanner.SelectDefaultTarget(options, z1.Id));
        Assert.Equal(options[0], CadImportPlanner.SelectDefaultTarget(options, "zone_unknown"));
        Assert.Equal(options[0], CadImportPlanner.SelectDefaultTarget(options, null));
        CadImportTargetOption fallback = CadImportPlanner.SelectDefaultTarget(Array.Empty<CadImportTargetOption>(), z1.Id);
        Assert.Equal("New zone", fallback.Label);
        Assert.True(fallback.IsNewZone);
        Assert.False(fallback.Target.Kind == CadImportTargetKind.ExistingZone);
    }

    [Fact]
    public void Summarize_ReportsFormatStatisticsPlaceholdersBboxAndWarnings()
    {
        CadImportResult result = CadSynthetic.Dxf(
            @"C:\drawings\plant.dxf",
            new[]
            {
                ("CNC_VMC850", new CadVec3(0, 0, 0), 0.0, (Dictionary<string, string>?)null),
                ("CONVEYOR", new CadVec3(3000, 0, 0), 0.0, null),
                ("WRAPPER", new CadVec3(6000, 0, 0), 0.0, null)
            },
            triangles: 512, vertices: 640, warnings: new[] { "assumed mm", " " });

        CadImportSummary summary = CadImportPlanner.Summarize(result);
        Assert.Equal("plant.dxf", summary.FileName);
        Assert.Equal("dxf", summary.Format);
        Assert.Equal(1.0, summary.Deflection);
        Assert.Equal(4, summary.NodeCount); // root + 3 placeholder nodes
        Assert.Equal(2, summary.LayerCount);
        Assert.Equal(512, summary.TriangleCount);
        Assert.Equal(640, summary.VertexCount);
        Assert.Equal(3, summary.PlaceholderCount);
        Assert.True(summary.HasPlaceholders);
        Assert.Equal(1, summary.WarningCount); // whitespace-only warnings filtered
        Assert.Equal(new[] { "assumed mm" }, summary.Warnings);
        Assert.Equal("10000 × 0 × 10000 mm", summary.BboxSizeText);
        Assert.Contains("min (0, 0, -5000)", summary.BboxText);
        Assert.False(summary.FromCache);
        Assert.Equal(CadSynthetic.SampleSha, summary.Sha256);
        Assert.Equal(CadSynthetic.SampleGlbPath, summary.GlbPath);
    }

    [Fact]
    public void DescribeError_MapsEveryFailureKindToStructuredCardWithHint()
    {
        // Missing sidecar.
        CadImportError missing = CadImportPlanner.DescribeError(
            new CadSidecarNotFoundException("CAD sidecar not found: python missing", "See docs/cad-import.md."), "plan.dxf");
        Assert.Equal("sidecar_not_found", missing.Code);
        Assert.Equal("CAD converter not found", missing.Title);
        Assert.Contains("sidecar not found", missing.Message);
        Assert.Contains("docs/cad-import.md", missing.Hint);

        // DWG unsupported (sidecar error, no hint) → export-as-DXF hint.
        var dwgFailure = new CadSidecarFailedException(
            "sidecar failed", 1, "traceback", errorLine: "DWG files are not supported by cad-convert yet.",
            errorCode: "unsupported_format", hint: null);
        CadImportError dwg = CadImportPlanner.DescribeError(dwgFailure, "drawing.dwg");
        Assert.Equal("unsupported_format", dwg.Code);
        Assert.Equal("Unsupported CAD format", dwg.Title);
        Assert.Contains("DWG", dwg.Message);
        Assert.Contains("DXF", dwg.Hint);

        // Sidecar-provided hint wins.
        CadImportError hinted = CadImportPlanner.DescribeError(
            new CadSidecarFailedException("failed", 1, "", errorLine: "DWG not supported", errorCode: "unsupported_format",
                hint: "Convert the DWG to DXF first (LibreDWG)."), "drawing.dwg");
        Assert.Equal("Convert the DWG to DXF first (LibreDWG).", hinted.Hint);

        // Missing optional dependency.
        CadImportError dependency = CadImportPlanner.DescribeError(
            new CadSidecarFailedException("failed", 1, "ModuleNotFoundError: OCP", errorLine: "STEP converter dependency missing",
                errorCode: "dependency_missing", hint: null), "part.step");
        Assert.Equal("dependency_missing", dependency.Code);
        Assert.Equal("CAD converter dependency missing", dependency.Title);
        Assert.Contains("requirements-step.txt", dependency.Hint);
        Assert.Contains("STEP converter dependency missing", dependency.Message);

        // Generic sidecar failure.
        CadImportError generic = CadImportPlanner.DescribeError(
            new CadSidecarFailedException("failed", 2, "stderr", errorLine: "boom", errorCode: null, hint: null), "x.dxf");
        Assert.Equal("sidecar_failed", generic.Code);
        Assert.Equal("CAD conversion failed", generic.Title);
        Assert.Contains("docs/cad-import.md", generic.Hint);
        Assert.Equal("boom", generic.Message);

        // Timeout.
        CadImportError timeout = CadImportPlanner.DescribeError(
            new CadSidecarTimeoutException("timed out after 5 min", TimeSpan.FromMinutes(5), ""), "x.dxf");
        Assert.Equal("sidecar_timeout", timeout.Code);
        Assert.Equal("CAD conversion timed out", timeout.Title);
        Assert.Contains("timed out", timeout.Message);
        Assert.Contains("Timeout", timeout.Hint);

        // Invalid output.
        CadImportError invalid = CadImportPlanner.DescribeError(new CadOutputInvalidException("GLB missing"), "x.ifc");
        Assert.Equal("invalid_output", invalid.Code);
        Assert.Equal("Invalid CAD converter output", invalid.Title);
        Assert.Contains("GLB missing", invalid.Message);
        Assert.Contains("model.glb", invalid.Hint);

        // Input / argument / IO / cancel / unknown.
        Assert.Equal("input_missing", CadImportPlanner.DescribeError(new FileNotFoundException("gone"), "x.dxf").Code);
        Assert.Equal("invalid_arguments", CadImportPlanner.DescribeError(new ArgumentException("bad"), "x.dxf").Code);
        Assert.Equal("invalid_arguments", CadImportPlanner.DescribeError(new ArgumentOutOfRangeException("d"), "x.dxf").Code);
        Assert.Equal("io_error", CadImportPlanner.DescribeError(new IOException("locked"), "x.dxf").Code);
        Assert.Equal("cancelled", CadImportPlanner.DescribeError(new OperationCanceledException(), "x.dxf").Code);
        CadImportError unknown = CadImportPlanner.DescribeError(new InvalidOperationException("?"), "x.dxf");
        Assert.Equal("conversion_failed", unknown.Code);
        Assert.Contains("docs/cad-import.md", unknown.Hint);
    }

    // ---------- view model: form + validation ----------

    [Fact]
    public void ViewModel_Defaults_FromEditorSelection_AndPresetsInput()
    {
        PlantLayout plant = PlantLayout.Create("Hall", "plant_hall");
        PlantZone z1 = plant.AddZone("Hall A");
        PlantZone z2 = plant.AddZone("Hall B");
        plant.AddLine(z2.Id, "Line B");
        var editor = NewEditor(out var undo, plant);
        editor.SelectedNode = editor.FindNode("plant_hall"); // root selected → no target zone
        Assert.True(undo.CanUndo == false);

        var vm = new CadImportViewModel(editor);
        Assert.True(vm.IsIdle);
        Assert.Equal(CadImportState.Idle, vm.State);
        Assert.Equal(4, vm.FormatOptions.Count);
        Assert.Equal("auto", vm.SelectedFormat);
        Assert.Equal("1.0", vm.DeflectionText);
        Assert.Equal("", vm.DetectedFormat);
        Assert.False(vm.HasDetectedFormat);
        Assert.Equal(3, vm.TargetOptions.Count);
        Assert.True(vm.SelectedTargetOption!.IsNewZone);
        Assert.False(vm.CanStart);
        Assert.False(vm.HasError);
        Assert.False(vm.HasSummary);
        Assert.False(vm.CanOpenAlignment);

        var (path, dir) = TempCadFile("Plant Alpha.dxf");
        try
        {
            vm.SetInputFile(path);
            Assert.Equal("dxf", vm.DetectedFormat);
            Assert.Equal("DXF", vm.DetectedFormatLabel);
            Assert.Equal("Plant Alpha", vm.Name);
            Assert.True(vm.CanStart);

            // Selecting a line inside Hall B makes that zone the default target.
            editor.SelectedNode = editor.FindNode("line_1");
            vm.RefreshTargets();
            Assert.False(vm.SelectedTargetOption!.IsNewZone);
            Assert.Equal(z2.Id, vm.SelectedTargetOption.ZoneId);
            Assert.Equal(z2.Id, vm.SelectedTargetOption.Target.ZoneId);
            vm.RefreshTargets(z1.Id);
            Assert.Equal(z1.Id, vm.SelectedTargetOption!.ZoneId);

            // Unsupported extensions surface in the detected-format badge.
            vm.InputPath = Path.Combine(dir, "drawing.dwg");
            Assert.Equal("dwg", vm.DetectedFormat);
            Assert.True(vm.DetectedFormatIsUnsupported);
            Assert.Contains("DXF", vm.DetectedFormatLabel);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_Validation_BlocksInvalidDeflectionAndDwg_WithoutCallingConverter()
    {
        var editor = NewEditor(out _);
        int calls = 0;
        CadImportViewModel vm = New(editor, (req, p, ct) =>
        {
            calls++;
            return Task.FromResult(SampleDxfResult(req.InputPath));
        });

        var (dxfPath, dir) = TempCadFile("cell.dxf");
        try
        {
            vm.SetInputFile(dxfPath);
            vm.DeflectionText = "0";
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsIdle);
            Assert.True(vm.HasValidationError);
            Assert.Contains("Deflection", vm.ValidationError);
            Assert.Equal(0, calls);

            vm.DeflectionText = "abc";
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.HasValidationError);
            Assert.Equal(0, calls);

            vm.DeflectionText = "1.0";
            Assert.False(vm.HasValidationError);

            // DWG is rejected before any conversion starts.
            string dwg = Path.Combine(dir, "legacy.dwg");
            File.WriteAllText(dwg, "dwg");
            vm.InputPath = dwg;
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsIdle);
            Assert.True(vm.HasValidationError);
            Assert.Contains("DWG", vm.ValidationError);
            Assert.Contains("DXF", vm.ValidationError);
            Assert.Equal(0, calls);

            // Missing file.
            vm.InputPath = Path.Combine(dir, "missing.dxf");
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.HasValidationError);
            Assert.Contains("not found", vm.ValidationError);
            Assert.Equal(0, calls);
        }
        finally { Cleanup(dir); }
    }

    private static CadImportViewModel New(
        PlantEditorViewModel? editor,
        Func<CadImportRequest, IProgress<CadConversionProgress>, CancellationToken, Task<CadImportResult>> converter)
        => new(editor, converter);

    // ---------- view model: state machine ----------

    [Fact]
    public async Task ViewModel_SuccessFlow_ReportsProgress_AppliesToPlant_AndRaisesEvents()
    {
        var editor = NewEditor(out var undo);
        var (path, dir) = TempCadFile("cell.dxf");
        try
        {
            CadImportResult result = SampleDxfResult(path);
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            CadImportRequest? capturedRequest = null;
            IProgress<CadConversionProgress>? capturedProgress = null;

            var vm = new CadImportViewModel(editor, async (request, progress, ct) =>
            {
                capturedRequest = request;
                capturedProgress = progress;
                progress.Report(new CadConversionProgress { Stage = "detect", Progress = 0.05, Message = "Format: dxf" });
                await gate.Task.WaitAsync(ct);
                progress.Report(new CadConversionProgress { Stage = "export", Progress = 0.9, Message = "Writing model.glb" });
                return result;
            });
            var opened = new List<(CadImportResult Result, string LineId)>();
            int finished = 0;
            vm.OpenAlignmentRequested += (r, line) => opened.Add((r, line));
            vm.FinishedRequested += () => finished++;

            vm.SetInputFile(path);
            vm.Name = "Machining Hall";
            vm.DeflectionText = "2.5";
            vm.SelectedFormatOption = vm.FormatOptions.Single(o => o.Value == "dxf");

            Task startTask = vm.StartCommand.ExecuteAsync(null);

            // Converting state.
            Assert.True(vm.IsConverting);
            Assert.Equal(CadImportState.Converting, vm.State);
            Assert.False(vm.IsFormEnabled);
            Assert.False(vm.StartCommand.CanExecute(null));
            Assert.True(vm.CancelCommand.CanExecute(null));
            Assert.Equal(5.0, vm.ProgressPercent, 3);
            Assert.Equal("detect", vm.ProgressStage);
            Assert.Contains("Format: dxf", vm.StageText);
            Assert.Contains("Detecting", vm.StageText);

            // Progress forward.
            capturedProgress!.Report(new CadConversionProgress { Stage = "parse", Progress = 0.4, Message = "Scanning entities" });
            Assert.Equal(40.0, vm.ProgressPercent, 3);
            Assert.Contains("Parsing", vm.StageText);
            Assert.Contains("Scanning entities", vm.StageText);

            // Finish conversion.
            gate.SetResult();
            await startTask;

            Assert.NotNull(capturedRequest);
            Assert.Equal(Path.GetFullPath(path), capturedRequest!.InputPath);
            Assert.Equal("dxf", capturedRequest.Format);
            Assert.Equal(2.5, capturedRequest.Deflection);
            Assert.Equal("Machining Hall", capturedRequest.Name);
            Assert.True(capturedRequest.Target.Kind == CadImportTargetKind.NewZone);

            Assert.True(vm.IsSuccess);
            Assert.False(vm.HasError);
            Assert.False(vm.HasValidationError);
            Assert.Same(result, vm.Result);
            Assert.NotNull(vm.Summary);
            Assert.Equal(100.0, vm.ProgressPercent, 3);
            Assert.Equal("done", vm.ProgressStage);
            Assert.Contains("Conversion complete", vm.StageText);
            Assert.Equal(2, vm.PlaceholderCount);
            Assert.True(vm.HasPlaceholders);
            Assert.Equal("Format: DXF · deflection 1 mm", vm.SummaryFormatLine);
            Assert.Equal("Nodes: 3 · Layers: 2 · Triangles: 120 · Vertices: 180", vm.SummaryGeometryLine);
            Assert.Contains("Placeholders: 2", vm.SummaryPlaceholderLine);
            Assert.Contains("10000 × 0 × 10000 mm", vm.SummaryBboxLine);
            Assert.Contains("Warnings: 2", vm.SummaryWarningsLine);
            Assert.Equal(2, vm.Warnings.Count);
            Assert.True(vm.HasWarnings);
            Assert.True(vm.CanOpenAlignment);
            Assert.True(vm.CanFinish);
            Assert.True(vm.CanReset);

            // Applied to the plant as one undoable import.
            Assert.NotNull(editor.Plant);
            PlantLayout planted = editor.Plant!;
            PlantZone zone = Assert.Single(planted.Zones);
            Assert.Equal("zone_1", zone.Id);
            Assert.Equal("Machining Hall", zone.Name);
            PlantLine line = Assert.Single(zone.Lines);
            Assert.Equal("line_1", line.Id);
            Assert.Equal("CAD Import", line.Name);
            Assert.Empty(line.Stations);
            Assert.Equal("line_1", editor.SelectedNode!.Id);
            Assert.Same(result, editor.LastCadImport);
            Assert.Equal("line_1", editor.LastCadImportLineId);
            Assert.True(editor.HasCadImport);
            Assert.True(undo.CanUndo);
            Assert.Contains("Imported CAD: cell.dxf", editor.StatusText);

            PlantCadSource source = planted.CadSource!;
            Assert.Equal(Path.GetFullPath(path), source.InputPath);
            Assert.Equal("cell.dxf", source.FileName);
            Assert.Equal("dxf", source.Format);
            Assert.Equal(1.0, source.Deflection);
            Assert.Equal(CadSynthetic.SampleSha, source.Sha256);
            Assert.Equal(CadSynthetic.SampleGlbPath, source.GlbPath);
            Assert.Equal(CadSynthetic.SampleMetadataPath, source.MetadataPath);
            Assert.Equal(120, source.TriangleCount);
            Assert.Equal(3, source.NodeCount);
            Assert.Equal(2, source.LayerCount);
            Assert.Equal(2, source.PlaceholderCount);
            Assert.Equal(2, source.WarningCount);
            Assert.NotNull(source.ImportedAtUtc);

            // Open alignment hands the result + created line to the host.
            vm.OpenAlignmentCommand.Execute(null);
            var request = Assert.Single(opened);
            Assert.Same(result, request.Result);
            Assert.Equal("line_1", request.LineId);
            Assert.Equal(0, finished);
            vm.FinishCommand.Execute(null);
            Assert.Equal(1, finished);

            // Reset returns to idle and clears the outcome.
            vm.ResetCommand.Execute(null);
            Assert.True(vm.IsIdle);
            Assert.Null(vm.Result);
            Assert.Null(vm.Summary);
            Assert.False(vm.CanOpenAlignment);

            // Undo removes plant + zone + line + CadSource; redo restores everything.
            undo.Undo();
            Assert.Null(editor.Plant);
            Assert.Null(editor.SelectedNode);
            undo.Redo();
            Assert.NotNull(editor.Plant);
            Assert.Equal("Machining Hall", editor.Plant!.Zones.Single().Name);
            Assert.NotNull(editor.Plant.CadSource);
            Assert.Equal(CadSynthetic.SampleSha, editor.Plant.CadSource!.Sha256);
            Assert.Equal("line_1", editor.Plant.Zones.Single().Lines.Single().Id);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_SuccessFlow_WithoutEditor_StillProducesSummaryAndAlignmentEvent()
    {
        var (path, dir) = TempCadFile("solo.dxf");
        try
        {
            CadImportResult result = SampleDxfResult(path);
            var vm = new CadImportViewModel(null, (req, p, ct) => Task.FromResult(result));
            vm.SetInputFile(path);
            var opened = new List<(CadImportResult Result, string LineId)>();
            vm.OpenAlignmentRequested += (r, l) => opened.Add((r, l));

            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsSuccess);
            Assert.Same(result, vm.Result);
            Assert.NotNull(vm.Summary);
            Assert.True(vm.CanOpenAlignment);
            vm.OpenAlignmentCommand.Execute(null);
            var request = Assert.Single(opened);
            Assert.Same(result, request.Result);
            Assert.Equal("", request.LineId);
            Assert.Null(vm.CreateAlignmentViewModel());
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_TargetsSelectedLinesZone_AndAppendsLineToExistingZone()
    {
        PlantLayout plant = PlantLayout.Create("Hall", "plant_hall");
        PlantZone hallA = plant.AddZone("Hall A");
        PlantZone hallB = plant.AddZone("Hall B");
        plant.AddLine(hallB.Id, "Line B");
        var editor = NewEditor(out var undo, plant);
        // The editor works on a clone of the supplied plant.
        PlantLayout live = editor.Plant!;
        PlantLine lineB = live.FindLine("line_1")!;
        PlantZone liveZoneB = live.FindZone("zone_2")!;
        editor.SelectedNode = editor.FindNode(lineB.Id);
        int plantChanges = 0;
        editor.PlantChanged += () => plantChanges++;

        var (path, dir) = TempCadFile("cell_b.dxf");
        try
        {
            CadImportResult result = SampleDxfResult(path);
            var vm = new CadImportViewModel(editor, (req, p, ct) => Task.FromResult(result));
            vm.SetInputFile(path);

            // The selected line's zone is the default target.
            Assert.False(vm.SelectedTargetOption!.IsNewZone);
            Assert.Equal(liveZoneB.Id, vm.SelectedTargetOption.ZoneId);
            vm.Name = "CNC Cell";

            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsSuccess);
            Assert.Equal(2, live.Zones.Count);
            Assert.Equal(2, live.Zones.Count);
            Assert.Equal(2, liveZoneB.Lines.Count);
            PlantLine imported = liveZoneB.Lines[1];
            Assert.Equal("CNC Cell", imported.Name);
            Assert.Equal("line_2", imported.Id);
            Assert.Equal("line_2", editor.SelectedNode!.Id);
            Assert.NotNull(live.CadSource);
            Assert.Equal(1, plantChanges);
            Assert.True(undo.CanUndo);

            undo.Undo();
            PlantLayout afterUndo = editor.Plant!;
            Assert.Equal(2, afterUndo.Zones.Count);
            Assert.Single(afterUndo.FindZone("zone_2")!.Lines);
            Assert.Null(afterUndo.CadSource);
            Assert.Equal(lineB.Id, editor.SelectedNode!.Id);
            undo.Redo();
            PlantLayout afterRedo = editor.Plant!;
            Assert.Equal(2, afterRedo.Zones.Count);
            Assert.Equal(2, afterRedo.FindZone("zone_2")!.Lines.Count);
            Assert.NotNull(afterRedo.CadSource);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_ErrorFlow_ShowsStructuredError_AndAllowsRetry()
    {
        var editor = NewEditor(out _);
        var (path, dir) = TempCadFile("fail_then_pass.dxf");
        try
        {
            CadImportResult result = SampleDxfResult(path);
            bool shouldFail = true;
            Exception failure = new CadSidecarNotFoundException("CAD sidecar not found: python missing", "Install tools/cad-convert.");
            var vm = new CadImportViewModel(editor, (req, p, ct) =>
            {
                if (shouldFail) throw failure;
                return Task.FromResult(result);
            });
            vm.SetInputFile(path);

            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsError);
            Assert.Equal(CadImportState.Error, vm.State);
            Assert.False(vm.IsSuccess);
            Assert.Null(vm.Result);
            Assert.Null(vm.Summary);
            Assert.Null(editor.Plant);
            Assert.True(vm.HasError);
            Assert.NotNull(vm.Error);
            Assert.Equal("sidecar_not_found", vm.Error!.Code);
            Assert.Equal("CAD converter not found", vm.ErrorTitle);
            Assert.Contains("CAD sidecar not found", vm.ErrorMessage);
            Assert.Contains("docs/cad-import.md", vm.ErrorHint);
            Assert.Equal(vm.Error.Code, vm.ErrorCode);
            Assert.True(vm.HasErrorHint);
            Assert.True(vm.HasErrorCode);
            Assert.True(vm.IsFormEnabled);
            Assert.True(vm.CanStart);
            Assert.False(vm.CanOpenAlignment);
            Assert.Equal("", vm.StageText);

            // Retry succeeds and clears the previous error.
            shouldFail = false;
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsSuccess);
            Assert.False(vm.HasError);
            Assert.Null(vm.Error);
            Assert.NotNull(editor.Plant);

            // Timeout card.
            shouldFail = true;
            failure = new CadSidecarTimeoutException("CAD sidecar timed out after 00:05:00.", TimeSpan.FromMinutes(5), "");
            vm.ResetCommand.Execute(null);
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsError);
            Assert.Equal("sidecar_timeout", vm.Error!.Code);
            Assert.Equal("CAD conversion timed out", vm.ErrorTitle);
            Assert.Contains("discarded", vm.ErrorHint);

            // Invalid output card (retry directly from the error state).
            failure = new CadOutputInvalidException("CAD sidecar did not produce model.glb.");
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsError);
            Assert.Equal("invalid_output", vm.Error!.Code);
            Assert.Equal("Invalid CAD converter output", vm.ErrorTitle);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_CancelFlow_StopsConversion_AndAllowsRestart()
    {
        var editor = NewEditor(out _);
        var (path, dir) = TempCadFile("slow.dxf");
        try
        {
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            bool shouldBlock = true;
            CadImportResult result = SampleDxfResult(path);
            var vm = new CadImportViewModel(editor, async (req, progress, ct) =>
            {
                if (shouldBlock)
                {
                    started.TrySetResult();
                    await Task.Delay(Timeout.Infinite, ct);
                }
                return result;
            });
            vm.SetInputFile(path);

            Task task = vm.StartCommand.ExecuteAsync(null);
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(vm.IsConverting);
            Assert.True(vm.CancelCommand.CanExecute(null));

            vm.CancelCommand.Execute(null);
            await task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.True(vm.IsCancelled);
            Assert.Equal(CadImportState.Cancelled, vm.State);
            Assert.False(vm.HasError);
            Assert.Null(vm.Error);
            Assert.Null(vm.Result);
            Assert.Null(editor.Plant);
            Assert.Contains("cancelled", vm.StageText, StringComparison.OrdinalIgnoreCase);
            Assert.True(vm.CanStart);
            Assert.False(vm.CanOpenAlignment);
            Assert.True(vm.CanReset);

            // Restart after cancel works.
            shouldBlock = false;
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsSuccess);
            Assert.NotNull(editor.Plant);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_CachedResult_IsMarkedInSummary()
    {
        var (path, dir) = TempCadFile("cached.dxf");
        try
        {
            CadImportResult result = CadSynthetic.Dxf(
                path,
                new[] { ("CNC_VMC850", new CadVec3(0, 0, 0), 0.0, (Dictionary<string, string>?)null) },
                fromCache: true);
            var vm = new CadImportViewModel(null, (req, p, ct) => Task.FromResult(result));
            vm.SetInputFile(path);
            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsSuccess);
            Assert.True(vm.Summary!.FromCache);
            Assert.EndsWith("(from cache)", vm.SummarySourceLine);
        }
        finally { Cleanup(dir); }
    }

    [Fact]
    public async Task ViewModel_ChangingInputAfterOutcome_ResetsToIdle()
    {
        var (path, dir) = TempCadFile("first.dxf");
        var (secondPath, secondDir) = TempCadFile("second.dxf");
        try
        {
            CadImportResult result = SampleDxfResult(path);
            var vm = new CadImportViewModel(null, (req, p, ct) => Task.FromResult(result));
            vm.SetInputFile(path);
            await vm.StartCommand.ExecuteAsync(null);
            Assert.True(vm.IsSuccess);

            vm.InputPath = secondPath;
            Assert.True(vm.IsIdle);
            Assert.Null(vm.Result);
            Assert.Null(vm.Summary);
            Assert.False(vm.HasSummary);
            Assert.False(vm.HasError);
            Assert.Equal("second", vm.Name);
        }
        finally
        {
            Cleanup(dir);
            Cleanup(secondDir);
        }
    }
}
