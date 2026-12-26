using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// End-to-end M1b UI + M8 check against the real Python sidecar in <c>tools/cad-convert</c>:
/// generate a tiny DXF with block INSERTs, convert it through <see cref="CadConversionService"/> via
/// <see cref="CadImportViewModel"/>, auto-match the placeholders, apply them as stations and verify
/// positions / rotations / footprints and geometry. Returns early (passes trivially) when the sidecar
/// venv or <c>ezdxf</c> is not installed.
/// </summary>
public class CadPlacementIntegrationTests
{
    private static (int ExitCode, string StdOut, string StdErr) RunProcess(string executable, string arguments, int timeoutMs = 60000)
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
        doc.layers.add("EQUIPMENT", color=3)
        doc.layers.add("WALLS", color=7)
        msp = doc.modelspace()
        msp.add_lwpolyline([(0, 0), (14000, 0), (14000, 6000), (0, 6000)], close=True, dxfattribs={"layer": "WALLS"})

        def add_block(name):
            block = doc.blocks.new(name=name, base_point=(0, 0))
            block.add_lwpolyline([(-600, -500), (600, -500), (600, 500), (-600, 500)], close=True)

        add_block("CNC_VMC850")
        add_block("CONVEYOR")
        add_block("MYSTERY_WIDGET")
        msp.add_blockref("CNC_VMC850", (2500, 3000), dxfattribs={"layer": "EQUIPMENT", "rotation": 90.0})
        msp.add_blockref("CONVEYOR", (7000, 3000), dxfattribs={"layer": "EQUIPMENT"})
        msp.add_blockref("MYSTERY_WIDGET", (11000, 3000), dxfattribs={"layer": "EQUIPMENT"})
        doc.saveas(out)
        """;

    [Fact]
    public async Task RealSidecar_Dxf_ImportWizard_AlignsPlaceholders_AppliesStations_AndCaches()
    {
        string? sidecarDirectory = CadSidecarLocator.ResolveSidecarDirectory();
        if (sidecarDirectory == null)
            return; // sidecar not present in this checkout
        string? venvPython = CadSidecarLocator.FindVenvPython(sidecarDirectory);
        if (venvPython == null)
            return; // venv not created
        (int probeExit, _, _) = RunProcess(venvPython, "-c \"import ezdxf, numpy\"");
        if (probeExit != 0)
            return; // base sidecar requirements are not installed

        string root = CadTestEnv.NewTempDirectory("vp-cad-m8-it-");
        try
        {
            string dxf = Path.Combine(root, "plan.dxf");
            string script = Path.Combine(root, "make_plan.py");
            File.WriteAllText(script, MakePlanScript);
            (int genExit, _, string genErr) = RunProcess(venvPython, "\"" + script + "\" \"" + dxf + "\"");
            Assert.True(genExit == 0 && File.Exists(dxf), "Could not generate the DXF fixture: " + genErr);

            var options = new CadSidecarOptions
            {
                CacheDirectory = Path.Combine(root, "cache"),
                Timeout = TimeSpan.FromMinutes(2)
            };
            var service = new CadConversionService(options, environmentReader: _ => null);
            var undo = new UndoRedoManager { RecordingEnabled = true };
            var editor = new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo);

            // 1) Wizard: convert with the real sidecar and apply the import metadata to the plant.
            var vm = new CadImportViewModel(editor,
                (request, progress, ct) => service.ConvertAsync(request.InputPath, request.Format, request.Deflection, progress, ct));
            vm.SetInputFile(dxf);
            vm.Name = "CAD Cell";
            vm.RefreshTargets();
            Assert.True(vm.SelectedTargetOption!.IsNewZone);
            Assert.Equal("dxf", vm.DetectedFormat);

            await vm.StartCommand.ExecuteAsync(null);

            Assert.True(vm.IsSuccess, vm.HasError ? vm.ErrorTitle + ": " + vm.ErrorMessage : "state=" + vm.State);
            Assert.Equal(3, vm.PlaceholderCount);
            Assert.Contains("Format: DXF", vm.SummaryFormatLine);
            Assert.Contains("Placeholders: 3", vm.SummaryPlaceholderLine);

            PlantLayout plant = editor.Plant!;
            Assert.Equal("CAD Cell", plant.Name);
            Assert.Equal("CAD Cell", plant.Zones.Single().Name);
            Assert.Equal("CAD Import", plant.Zones.Single().Lines.Single().Name);
            Assert.NotNull(plant.CadSource);
            Assert.Equal("dxf", plant.CadSource!.Format);
            Assert.Equal(CadConversionService.ComputeFileSha256(dxf), plant.CadSource.Sha256);
            Assert.Equal(3, plant.CadSource.PlaceholderCount);
            Assert.Equal("plan.dxf", plant.CadSource.FileName);
            Assert.True(plant.CadSource.TriangleCount > 0);
            Assert.True(plant.CadSource.NodeCount > 0);

            // 2) M8 alignment: placeholders are listed, typical block names auto-match, the unknown one stays unmatched.
            CadAlignmentViewModel alignment = editor.CreateCadAlignmentViewModel(vm.Result!);
            Assert.Equal(3, alignment.TotalCount);
            Assert.Equal(2, alignment.AutoMatchedCount);
            Assert.Equal(2, alignment.MatchedCount);
            Assert.Equal(1, alignment.UnmatchedCount);
            Assert.Equal("CNC_VMC850", alignment.Rows[0].SourceName);
            Assert.Equal("eq.cnc.vmc850@1.2.0", alignment.Rows[0].SelectedModelId);
            Assert.True(alignment.Rows[0].IsAutoMatched);
            Assert.Equal("X 2500 · Y 0 · Z -3000 mm", alignment.Rows[0].PositionText);
            Assert.Equal("90°", alignment.Rows[0].RotationText);
            Assert.Equal("CONVEYOR", alignment.Rows[1].SourceName);
            Assert.Equal("eq.conveyor.belt@1.0.0", alignment.Rows[1].SelectedModelId);
            Assert.Equal("X 7000 · Y 0 · Z -3000 mm", alignment.Rows[1].PositionText);
            Assert.Equal("MYSTERY_WIDGET", alignment.Rows[2].SourceName);
            Assert.False(alignment.Rows[2].IsMatched);
            Assert.True(alignment.CanApply);

            // 3) Apply: stations get CAD positions / rotations and library footprints.
            alignment.ApplyCommand.Execute(null);
            CadAlignmentApplyResult applied = alignment.ApplyResult!;
            Assert.True(applied.Applied);
            Assert.Equal(new[] { "st_10", "st_20" }, applied.AddedStationIds.ToArray());
            var skipped = Assert.Single(applied.Skipped);
            Assert.Equal("MYSTERY_WIDGET", skipped.SourceName);
            Assert.Equal("unmatched", skipped.Reason);

            var stations = editor.Plant!.EnumerateStations().ToList();
            Assert.Equal(2, stations.Count);

            PlantStation vmc = stations[0];
            Assert.Equal("eq.cnc.vmc850@1.2.0", vmc.ModelId);
            Assert.Equal(2500f, vmc.Transform.Pos.X);
            Assert.Equal(0f, vmc.Transform.Pos.Y);
            Assert.Equal(-3000f, vmc.Transform.Pos.Z);
            Assert.Equal(90f, vmc.Transform.RotY);
            Assert.Equal(2400f, vmc.Footprint.Width);
            Assert.Equal(2200f, vmc.Footprint.Depth);
            Assert.Equal(1000f, vmc.Footprint.Clearance);

            PlantStation conveyor = stations[1];
            Assert.Equal("eq.conveyor.belt@1.0.0", conveyor.ModelId);
            Assert.Equal(7000f, conveyor.Transform.Pos.X);
            Assert.Equal(0f, conveyor.Transform.Pos.Y);
            Assert.Equal(-3000f, conveyor.Transform.Pos.Z);
            Assert.Equal(0f, conveyor.Transform.RotY);
            Assert.Equal(3000f, conveyor.Footprint.Width);
            Assert.Equal(900f, conveyor.Footprint.Depth);
            Assert.Equal(600f, conveyor.Footprint.Clearance);

            // Enough distance between the two stations → geometry service agrees with the layout.
            Assert.Empty(PlantGeometryService.QueryOverlaps(editor.Plant));
            PlantGeometryExport geometry = PlantGeometryService.ExportGeometry(editor.Plant, editor.Library);
            Assert.Equal(2, geometry.Stations.Count);
            Assert.Empty(geometry.Violations);

            // 4) Undo: first the alignment, then the import itself.
            undo.Undo();
            Assert.Empty(editor.Plant!.EnumerateStations());
            Assert.Equal("CAD Import", editor.Plant!.Zones.Single().Lines.Single().Name);
            undo.Undo();
            Assert.Null(editor.Plant);

            // 5) Re-import hits the conversion cache without invoking the sidecar.
            var vm2 = new CadImportViewModel(editor,
                (request, progress, ct) => service.ConvertAsync(request.InputPath, request.Format, request.Deflection, progress, ct));
            vm2.SetInputFile(dxf);
            await vm2.StartCommand.ExecuteAsync(null);
            Assert.True(vm2.IsSuccess);
            Assert.True(vm2.Result!.FromCache);
            Assert.True(vm2.Summary!.FromCache);
            Assert.EndsWith("(from cache)", vm2.SummarySourceLine);
            Assert.NotNull(editor.Plant);
        }
        finally
        {
            CadTestEnv.TryDelete(root);
        }
    }
}
