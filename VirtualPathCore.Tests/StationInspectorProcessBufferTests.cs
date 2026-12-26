using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// Station inspector process &amp; buffer editing (Deliverable 2): all seven cycle-time distributions,
/// validation of every editable field, undo merging, localized error keys and Scenario v1 export / import
/// round-trips containing the edited process / buffer blocks.
/// </summary>
public class StationInspectorProcessBufferTests
{
    private static PlantEditorViewModel NewEditor(out UndoRedoManager undo)
    {
        undo = new UndoRedoManager { RecordingEnabled = true };
        return new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo);
    }

    private static PlantStation AddStation(PlantEditorViewModel editor, string modelId = "eq.cnc.vmc850@1.2.0")
    {
        editor.AddZone();
        editor.AddLine();
        var station = editor.AddStation(modelId);
        Assert.NotNull(station);
        return station!;
    }

    private static ScenarioV1 LoadMachiningScenario() => ScenarioV1Json.Load(Path.Combine(AppContext.BaseDirectory, "contracts", "scenario-machining.json"));

    // ---------- cycle-time distributions ----------

    [Fact]
    public void StationInspector_WithoutProcess_ShowsDefaults_AndFirstCycleEditCreatesProcess()
    {
        var editor = NewEditor(out _);
        var station = AddStation(editor);
        var inspector = editor.StationInspector!;

        Assert.Equal(new[] { "constant", "uniform", "triangular", "normal", "lognormal", "exponential", "empirical" },
            inspector.CycleTimeDistOptions.ToArray());
        Assert.Equal("constant", inspector.CycleTimeDist);
        Assert.Equal(0f, inspector.CycleValue);
        Assert.Equal(0f, inspector.CycleMin);
        Assert.Equal(0f, inspector.CycleMax);
        Assert.Equal(0f, inspector.CycleMode);
        Assert.Equal(0f, inspector.CycleMean);
        Assert.Equal(1f, inspector.CycleStdDev);
        Assert.Equal(0f, inspector.CycleMu);
        Assert.Equal(1f, inspector.CycleSigma);
        Assert.Equal("", inspector.CycleSamples);
        Assert.True(inspector.ShowCycleValue);
        Assert.False(inspector.ShowCycleMin || inspector.ShowCycleMax || inspector.ShowCycleMode);
        Assert.False(inspector.ShowCycleMean || inspector.ShowCycleStdDev || inspector.ShowCycleMu || inspector.ShowCycleSigma || inspector.ShowCycleSamples);
        Assert.Equal("", inspector.SetupText);
        Assert.Equal("", inspector.MtbfText);
        Assert.Equal("", inspector.MttrText);
        Assert.Equal(0f, inspector.ScrapRate);
        Assert.Equal("", inspector.BufferInText);
        Assert.Equal("", inspector.BufferOutText);
        Assert.Null(station.Process);
        Assert.Null(station.Buffer);
        Assert.False(inspector.HasError);

        inspector.CycleValue = 30f;

        Assert.False(inspector.HasError, inspector.Error);
        Assert.NotNull(station.Process);
        Assert.Equal("constant", station.Process!.CycleTime!.Dist);
        Assert.Equal(30.0, station.Process.CycleTime.Value);
        Assert.Null(station.Process.CycleTime.Min);
        Assert.Equal("30", inspector.CycleValue.ToString("0.###", CultureInfo.InvariantCulture));
        Assert.Null(station.Process.CycleTime.Validate());
        Assert.Empty(editor.Plant!.Validate());
    }

    [Fact]
    public void StationInspector_EditsEveryCycleTimeDistribution_WithValidation()
    {
        var editor = NewEditor(out _);
        var station = AddStation(editor);
        var inspector = editor.StationInspector!;

        inspector.CycleValue = 30f;
        Assert.False(inspector.HasError, inspector.Error);

        // --- uniform: overlapping min/max carried over, cross-field range checked.
        inspector.CycleTimeDist = "uniform";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("uniform", station.Process!.CycleTime!.Dist);
        Assert.Null(station.Process.CycleTime.Value);
        Assert.True(inspector.ShowCycleMin && inspector.ShowCycleMax);
        Assert.False(inspector.ShowCycleMode || inspector.ShowCycleValue || inspector.ShowCycleMean || inspector.ShowCycleStdDev || inspector.ShowCycleMu || inspector.ShowCycleSigma || inspector.ShowCycleSamples);
        inspector.CycleMin = 10f;
        inspector.CycleMax = 40f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(10.0, station.Process.CycleTime.Min);
        Assert.Equal(40.0, station.Process.CycleTime.Max);

        inspector.CycleMin = 50f;   // min > max → rejected, field reverts
        Assert.True(inspector.HasError);
        Assert.False(string.IsNullOrWhiteSpace(inspector.Error));
        Assert.Equal(10.0, station.Process.CycleTime.Min);
        Assert.Equal(10f, inspector.CycleMin);
        inspector.CycleMin = 5f;    // valid → clears error
        Assert.False(inspector.HasError);
        Assert.Equal(5.0, station.Process.CycleTime.Min);

        // --- triangular: min/max carried over, mode defaults to the midpoint.
        inspector.CycleTimeDist = "triangular";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("triangular", station.Process.CycleTime.Dist);
        Assert.Equal(5.0, station.Process.CycleTime.Min);
        Assert.Equal(40.0, station.Process.CycleTime.Max);
        Assert.Equal(22.5, station.Process.CycleTime.Mode);
        Assert.True(inspector.ShowCycleMode && inspector.ShowCycleMin && inspector.ShowCycleMax);
        Assert.False(inspector.ShowCycleValue || inspector.ShowCycleMean || inspector.ShowCycleSamples);

        inspector.CycleMode = 20f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(20.0, station.Process.CycleTime.Mode);
        inspector.CycleMode = 60f;  // mode > max
        Assert.True(inspector.HasError);
        Assert.Equal(20.0, station.Process.CycleTime.Mode);
        Assert.Equal(20f, inspector.CycleMode);
        inspector.CycleMax = 15f;   // max < mode
        Assert.True(inspector.HasError);
        Assert.Equal(40.0, station.Process.CycleTime.Max);
        inspector.CycleMin = 25f;   // min > mode
        Assert.True(inspector.HasError);
        Assert.Equal(5.0, station.Process.CycleTime.Min);
        inspector.CycleMin = 8f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(8.0, station.Process.CycleTime.Min);
        Assert.Equal(20.0, station.Process.CycleTime.Mode);
        Assert.Equal(40.0, station.Process.CycleTime.Max);

        // --- normal: mean / stdDev with positivity checks.
        inspector.CycleTimeDist = "normal";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("normal", station.Process.CycleTime.Dist);
        Assert.True(inspector.ShowCycleMean && inspector.ShowCycleStdDev);
        Assert.False(inspector.ShowCycleMin || inspector.ShowCycleMax || inspector.ShowCycleMode || inspector.ShowCycleMu || inspector.ShowCycleSigma || inspector.ShowCycleSamples);
        Assert.Equal(0f, inspector.CycleMean);
        Assert.Equal(1f, inspector.CycleStdDev);
        inspector.CycleMean = 25f;
        inspector.CycleStdDev = 2.5f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(25.0, station.Process.CycleTime.Mean);
        Assert.Equal(2.5, station.Process.CycleTime.StdDev);
        Assert.Null(station.Process.CycleTime.Min);
        Assert.Null(station.Process.CycleTime.Max);
        inspector.CycleStdDev = 0f;
        Assert.True(inspector.HasError);
        Assert.Equal(2.5, station.Process.CycleTime.StdDev);
        Assert.Equal(2.5f, inspector.CycleStdDev);
        inspector.CycleMean = -1f;
        Assert.True(inspector.HasError);
        Assert.Equal(25.0, station.Process.CycleTime.Mean);
        inspector.CycleMean = 20f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(20.0, station.Process.CycleTime.Mean);

        // --- lognormal: mu (any finite value) / sigma (> 0).
        inspector.CycleTimeDist = "lognormal";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("lognormal", station.Process.CycleTime.Dist);
        Assert.True(inspector.ShowCycleMu && inspector.ShowCycleSigma);
        Assert.False(inspector.ShowCycleMean || inspector.ShowCycleStdDev || inspector.ShowCycleMin || inspector.ShowCycleSamples);
        inspector.CycleMu = 4.1f;
        inspector.CycleSigma = 0.15f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(4.1, station.Process.CycleTime.Mu);
        Assert.Equal(0.15, station.Process.CycleTime.Sigma);
        inspector.CycleSigma = 0f;
        Assert.True(inspector.HasError);
        Assert.Equal(0.15, station.Process.CycleTime.Sigma);
        inspector.CycleSigma = -0.2f;
        Assert.True(inspector.HasError);
        inspector.CycleMu = -1.5f;  // negative mu is valid for lognormal
        inspector.CycleSigma = 0.25f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(-1.5, station.Process.CycleTime.Mu);
        Assert.Equal(0.25, station.Process.CycleTime.Sigma);

        // --- exponential: mean must be > 0.
        inspector.CycleTimeDist = "exponential";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("exponential", station.Process.CycleTime.Dist);
        Assert.True(inspector.ShowCycleMean);
        Assert.False(inspector.ShowCycleStdDev || inspector.ShowCycleMu || inspector.ShowCycleSigma || inspector.ShowCycleMin || inspector.ShowCycleSamples);
        Assert.Equal(1f, inspector.CycleMean);
        inspector.CycleMean = 3.5f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(3.5, station.Process.CycleTime.Mean);
        inspector.CycleMean = 0f;
        Assert.True(inspector.HasError);
        Assert.Equal(3.5, station.Process.CycleTime.Mean);
        Assert.Equal(3.5f, inspector.CycleMean);
        inspector.CycleMean = 7f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(7.0, station.Process.CycleTime.Mean);

        // --- empirical: comma / semicolon / whitespace separated samples, optional brackets.
        inspector.CycleTimeDist = "empirical";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("empirical", station.Process.CycleTime.Dist);
        Assert.True(inspector.ShowCycleSamples);
        Assert.False(inspector.ShowCycleValue || inspector.ShowCycleMin || inspector.ShowCycleMean || inspector.ShowCycleStdDev || inspector.ShowCycleMu || inspector.ShowCycleSigma);
        Assert.Equal("7", inspector.CycleSamples); // carries the exponential mean over as the first sample
        inspector.CycleSamples = "4.5, 5, 6.2";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(new[] { 4.5, 5.0, 6.2 }, station.Process.CycleTime.Samples!.ToArray());
        Assert.Equal("4.5, 5, 6.2", inspector.CycleSamples);
        inspector.CycleSamples = "1, -2";
        Assert.True(inspector.HasError);
        Assert.Equal(new[] { 4.5, 5.0, 6.2 }, station.Process.CycleTime.Samples!.ToArray());
        Assert.Equal("4.5, 5, 6.2", inspector.CycleSamples);
        inspector.CycleSamples = "";
        Assert.True(inspector.HasError);
        Assert.Equal(3, station.Process.CycleTime.Samples!.Count);
        inspector.CycleSamples = "abc";
        Assert.True(inspector.HasError);
        inspector.CycleSamples = "[1, 2.5]";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(new[] { 1.0, 2.5 }, station.Process.CycleTime.Samples!.ToArray());
        Assert.Equal("1, 2.5", inspector.CycleSamples);
        inspector.CycleSamples = "1，2；3"; // full-width comma / semicolon separators
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(new[] { 1.0, 2.0, 3.0 }, station.Process.CycleTime.Samples!.ToArray());
        Assert.Equal("1, 2, 3", inspector.CycleSamples);

        Assert.Empty(editor.Plant!.Validate());
    }

    [Fact]
    public void StationInspector_RejectsInvalidOrNonApplicableCycleParameters_WithoutMutating()
    {
        var editor = NewEditor(out _);
        var station = AddStation(editor);
        var inspector = editor.StationInspector!;

        inspector.CycleTimeDist = "beta";
        Assert.True(inspector.HasError);
        Assert.Equal("constant", inspector.CycleTimeDist);
        Assert.Null(station.Process);

        inspector.CycleTimeDist = "Triangular"; // schema tokens are lowercase
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        inspector.CycleStdDev = 2f; // not part of constant
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        inspector.CycleMode = 3f;
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        inspector.CycleSamples = "1, 2";
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        inspector.CycleValue = float.NaN;
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        inspector.CycleValue = float.PositiveInfinity;
        Assert.True(inspector.HasError);
        Assert.Null(station.Process);

        // Valid edit clears the error card and creates the process.
        inspector.CycleValue = 12f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("constant", station.Process!.CycleTime!.Dist);
        Assert.Equal(12.0, station.Process.CycleTime.Value);

        inspector.CycleMode = 4f;
        Assert.True(inspector.HasError);
        Assert.Equal(12.0, station.Process.CycleTime.Value);
        Assert.Null(station.Process.CycleTime.Mode);

        inspector.CycleSamples = "1, 2";
        Assert.True(inspector.HasError);
        Assert.Equal("constant", station.Process.CycleTime.Dist);

        inspector.CycleTimeDist = "uniform";
        Assert.False(inspector.HasError, inspector.Error);
        inspector.CycleMode = 3f; // mode only exists on triangular
        Assert.True(inspector.HasError);
        Assert.Equal("uniform", station.Process.CycleTime.Dist);
        Assert.Null(station.Process.CycleTime.Mode);

        inspector.CycleSamples = "1, 2";
        Assert.True(inspector.HasError);
        Assert.Equal("uniform", station.Process.CycleTime.Dist);

        // Switching type carries overlapping values over and drops fields of the old type.
        inspector.CycleMin = 2f;
        inspector.CycleMax = 9f;
        Assert.False(inspector.HasError, inspector.Error);
        inspector.CycleTimeDist = "triangular";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(2.0, station.Process.CycleTime.Min);
        Assert.Equal(9.0, station.Process.CycleTime.Max);
        Assert.Equal(5.5, station.Process.CycleTime.Mode);
        Assert.Null(station.Process.CycleTime.Value);

        // Switching back to constant preserves the numeric value when there is one, otherwise falls back to 0.
        inspector.CycleTimeDist = "uniform";
        inspector.CycleTimeDist = "constant";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal("constant", station.Process.CycleTime.Dist);
        Assert.Equal(0.0, station.Process.CycleTime.Value);
        Assert.Null(station.Process.CycleTime.Min);
        Assert.Null(station.Process.CycleTime.Max);

        Assert.Empty(editor.Plant!.Validate());
        Assert.Null(station.Process.CycleTime.Validate());
    }

    // ---------- setup / mtbf / mttr / scrap / buffers ----------

    [Fact]
    public void StationInspector_EditsProcessAndBufferFields_WithValidationAndRevert()
    {
        var editor = NewEditor(out _);
        var station = AddStation(editor);
        var inspector = editor.StationInspector!;

        // Untouched scrap default keeps Process null (no accidental process creation).
        inspector.ScrapRate = 0f;
        Assert.False(inspector.HasError);
        Assert.Null(station.Process);

        inspector.ScrapRate = 0.015f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.NotNull(station.Process);
        Assert.Equal("constant", station.Process!.CycleTime!.Dist);
        Assert.Equal(0.0, station.Process.CycleTime.Value);
        Assert.Equal(0.015, station.Process.ScrapRate);
        Assert.Equal(0.015f, inspector.ScrapRate);

        inspector.ScrapRate = 1.5f;
        Assert.True(inspector.HasError);
        Assert.Equal(0.015, station.Process.ScrapRate);
        Assert.Equal(0.015f, inspector.ScrapRate);
        inspector.ScrapRate = -0.01f;
        Assert.True(inspector.HasError);
        Assert.Equal(0.015, station.Process.ScrapRate);
        inspector.ScrapRate = float.NaN;
        Assert.True(inspector.HasError);
        inspector.ScrapRate = 1f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(1.0, station.Process.ScrapRate);
        inspector.ScrapRate = 0.02f;
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(0.02, station.Process.ScrapRate);

        // Setup (>= 0, optional).
        inspector.SetupText = "600";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(600.0, station.Process.Setup);
        Assert.Equal("600", inspector.SetupText);
        inspector.SetupText = "-1";
        Assert.True(inspector.HasError);
        Assert.Equal(600.0, station.Process.Setup);
        Assert.Equal("600", inspector.SetupText);
        inspector.SetupText = "abc";
        Assert.True(inspector.HasError);
        Assert.Equal(600.0, station.Process.Setup);
        inspector.SetupText = "1,5"; // decimal comma accepted like NumericBox
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(1.5, station.Process.Setup);
        inspector.SetupText = "   ";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Null(station.Process.Setup);
        Assert.Equal("", inspector.SetupText);

        // MTBF (> 0, optional).
        inspector.MtbfText = "28800";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(28800.0, station.Process.Mtbf);
        inspector.MtbfText = "0";
        Assert.True(inspector.HasError);
        Assert.Equal(28800.0, station.Process.Mtbf);
        Assert.Equal("28800", inspector.MtbfText);
        inspector.MtbfText = "-10";
        Assert.True(inspector.HasError);
        inspector.MtbfText = "24000";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(24000.0, station.Process.Mtbf);
        inspector.MtbfText = "";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Null(station.Process.Mtbf);
        Assert.Equal("", inspector.MtbfText);

        // MTTR (>= 0, optional).
        inspector.MttrText = "0";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(0.0, station.Process.Mttr);
        inspector.MttrText = "-1";
        Assert.True(inspector.HasError);
        Assert.Equal(0.0, station.Process.Mttr);
        inspector.MttrText = "1200";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(1200.0, station.Process.Mttr);
        inspector.MttrText = "nope";
        Assert.True(inspector.HasError);
        Assert.Equal(1200.0, station.Process.Mttr);
        inspector.MttrText = "";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Null(station.Process.Mttr);

        // Buffers (whole numbers >= 0, optional; empty removes the side / the whole buffer).
        inspector.BufferInText = "-5";
        Assert.True(inspector.HasError);
        Assert.Null(station.Buffer);
        inspector.BufferInText = "6";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.NotNull(station.Buffer);
        Assert.Equal(6, station.Buffer!.In!.Capacity);
        Assert.Null(station.Buffer.Out);
        inspector.BufferOutText = "4";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(4, station.Buffer.Out!.Capacity);

        inspector.BufferInText = "-1";
        Assert.True(inspector.HasError);
        Assert.Equal(6, station.Buffer.In.Capacity);
        Assert.Equal("6", inspector.BufferInText);
        inspector.BufferInText = "1.5";
        Assert.True(inspector.HasError);
        Assert.Equal(6, station.Buffer.In.Capacity);
        inspector.BufferInText = "x";
        Assert.True(inspector.HasError);
        inspector.BufferInText = "99999999999";
        Assert.True(inspector.HasError);
        inspector.BufferInText = "+3";
        Assert.True(inspector.HasError);
        Assert.Equal(6, station.Buffer.In.Capacity);
        inspector.BufferInText = "0"; // capacity 0 is a valid whole number
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(0, station.Buffer.In.Capacity);
        inspector.BufferInText = "8";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Equal(8, station.Buffer.In.Capacity);

        inspector.BufferOutText = "";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Null(station.Buffer.Out);
        Assert.NotNull(station.Buffer);
        Assert.Equal(8, station.Buffer.In!.Capacity);
        Assert.Equal("", inspector.BufferOutText);
        inspector.BufferInText = "";
        Assert.False(inspector.HasError, inspector.Error);
        Assert.Null(station.Buffer);
        Assert.Equal("", inspector.BufferInText);
        Assert.Equal("", inspector.BufferOutText);

        Assert.Empty(editor.Plant!.Validate());
        Assert.Null(station.Process.Validate());
    }

    // ---------- undo / merge / stale inspector ----------

    [Fact]
    public void StationInspector_ProcessAndBufferEdits_AreUndoable_MergePerField_AndIgnoreStaleInspector()
    {
        var editor = NewEditor(out var undo);
        AddStation(editor);
        var inspector = editor.StationInspector!;

        // Same field edits merge into one undo step.
        inspector.SetupText = "100";
        inspector.SetupText = "200";
        Assert.Equal(200.0, editor.SelectedStation!.Process!.Setup);
        undo.Undo();
        Assert.Null(editor.SelectedStation!.Process);
        Assert.Equal("", editor.StationInspector!.SetupText);
        undo.Redo();
        Assert.Equal(200.0, editor.SelectedStation!.Process!.Setup);
        Assert.Equal("200", editor.StationInspector!.SetupText);

        // Different fields are separate undo entries; repeated edits of one field merge.
        var current = editor.StationInspector!;
        current.MtbfText = "24000";
        current.MtbfText = "30000";
        current.CycleTimeDist = "triangular"; // 0 / 1 / 2 defaults from the constant 0 cycle time
        current.CycleMax = 9f;                 // cross-field rules: widen max first, then mode, then min
        current.CycleMode = 6f;
        current.CycleMin = 5f;
        current.CycleMin = 5.5f;
        current.BufferInText = "6";
        current.BufferInText = "8";
        current.ScrapRate = 0.01f;
        current.ScrapRate = 0.02f;
        Assert.False(current.HasError, current.Error);

        var live = editor.SelectedStation!;
        Assert.Equal(200.0, live.Process!.Setup);
        Assert.Equal(30000.0, live.Process.Mtbf);
        Assert.Equal("triangular", live.Process.CycleTime!.Dist);
        Assert.Equal(5.5, live.Process.CycleTime.Min);
        Assert.Equal(6.0, live.Process.CycleTime.Mode);
        Assert.Equal(9.0, live.Process.CycleTime.Max);
        Assert.Equal(8, live.Buffer!.In!.Capacity);
        Assert.Equal(0.02, live.Process.ScrapRate);

        undo.Undo(); // merged scrap edits
        Assert.Null(editor.SelectedStation!.Process!.ScrapRate);
        Assert.Equal(0f, editor.StationInspector!.ScrapRate);
        undo.Undo(); // merged buffer edits
        Assert.Null(editor.SelectedStation!.Buffer);
        Assert.Equal("", editor.StationInspector!.BufferInText);
        undo.Undo(); // merged min edits (5 → 5.5, reverted to the 0 before the first min edit)
        Assert.Equal(0.0, editor.SelectedStation!.Process!.CycleTime!.Min);
        Assert.Equal(0f, editor.StationInspector!.CycleMin);
        Assert.Equal(6.0, editor.SelectedStation!.Process!.CycleTime.Mode);
        Assert.Equal(9.0, editor.SelectedStation!.Process!.CycleTime.Max);
        Assert.Equal(30000.0, editor.SelectedStation!.Process!.Mtbf);
        undo.Undo(); // mode 6 → back to the 1 of the 0 / 1 / 2 default
        Assert.Equal(1.0, editor.SelectedStation!.Process!.CycleTime!.Mode);
        Assert.Equal(9.0, editor.SelectedStation!.Process!.CycleTime.Max);

        // Stale inspector (after selecting another station) ignores every process / buffer edit.
        var stale = editor.StationInspector!;
        var firstStation = editor.SelectedStation!;
        editor.AddStation("eq.cnc.lathe@2.1.0"); // selects st_20 and creates a fresh inspector
        var secondStation = editor.SelectedStation!;
        Assert.NotSame(firstStation, secondStation);
        Assert.NotSame(stale, editor.StationInspector);

        stale.SetupText = "999";
        stale.MtbfText = "1";
        stale.MttrText = "2";
        stale.ScrapRate = 0.5f;
        stale.CycleValue = 99f;
        stale.CycleTimeDist = "normal";
        stale.CycleSamples = "1, 2, 3";
        stale.BufferInText = "5";
        stale.BufferOutText = "7";

        Assert.Equal(200.0, firstStation.Process!.Setup);
        Assert.Equal(30000.0, firstStation.Process.Mtbf);
        Assert.Null(firstStation.Process.Mttr);
        Assert.Null(firstStation.Process.ScrapRate);
        Assert.Equal("triangular", firstStation.Process.CycleTime!.Dist);
        Assert.Equal(0.0, firstStation.Process.CycleTime.Min);
        Assert.Null(firstStation.Buffer);
        Assert.Null(secondStation.Process);
        Assert.Null(secondStation.Buffer);
    }

    // ---------- Scenario v1 export / import round-trip ----------

    [Fact]
    public void StationInspector_ProcessAndBufferEdits_RoundTripThroughScenarioV1()
    {
        var editor = NewEditor(out var undo);
        var import = editor.ImportScenario(LoadMachiningScenario());
        Assert.True(import.IsValid, string.Join("; ", import.Issues.Select(i => $"{i.Code}: {i.Message}")));

        // st_30 starts as normal(25, 3, min 18, max 35) with an inbound buffer of 6 and no optional process fields.
        editor.SelectedNode = editor.FindNode("st_30");
        var st30 = editor.SelectedStation!;
        var insp30 = editor.StationInspector!;
        Assert.Equal("normal", insp30.CycleTimeDist);
        Assert.Equal(25f, insp30.CycleMean);
        Assert.Equal(3f, insp30.CycleStdDev);
        Assert.True(insp30.ShowCycleMean && insp30.ShowCycleStdDev);
        Assert.Equal("", insp30.SetupText);
        Assert.Equal("", insp30.MtbfText);
        Assert.Equal("", insp30.MttrText);
        Assert.Equal(0f, insp30.ScrapRate);
        Assert.Equal("6", insp30.BufferInText);
        Assert.Equal("", insp30.BufferOutText);

        insp30.CycleMean = 30f;
        insp30.CycleStdDev = 4f;
        insp30.SetupText = "120";
        insp30.MtbfText = "20000";
        insp30.MttrText = "900";
        insp30.ScrapRate = 0.02f;
        insp30.BufferOutText = "3";
        Assert.False(insp30.HasError, insp30.Error);

        var ct30 = st30.Process!.CycleTime!;
        Assert.Equal("normal", ct30.Dist);
        Assert.Equal(30.0, ct30.Mean);
        Assert.Equal(4.0, ct30.StdDev);
        Assert.Equal(18.0, ct30.Min);   // optional clamp bounds survive parameter edits
        Assert.Equal(35.0, ct30.Max);
        Assert.Equal(120.0, st30.Process.Setup);
        Assert.Equal(20000.0, st30.Process.Mtbf);
        Assert.Equal(900.0, st30.Process.Mttr);
        Assert.Equal(0.02, st30.Process.ScrapRate);
        Assert.Equal(6, st30.Buffer!.In!.Capacity);
        Assert.Equal(3, st30.Buffer.Out!.Capacity);

        // st_20 starts as triangular(55, 65, 80) with setup/MTBF/MTTR/scrap and buffers 6 / 4.
        editor.SelectedNode = editor.FindNode("st_20");
        var st20 = editor.SelectedStation!;
        var insp20 = editor.StationInspector!;
        Assert.Equal("triangular", insp20.CycleTimeDist);
        Assert.Equal(55f, insp20.CycleMin);
        Assert.Equal(65f, insp20.CycleMode);
        Assert.Equal(80f, insp20.CycleMax);
        Assert.Equal("600", insp20.SetupText);
        Assert.Equal("24000", insp20.MtbfText);
        Assert.Equal("1500", insp20.MttrText);
        Assert.Equal("6", insp20.BufferInText);
        Assert.Equal("4", insp20.BufferOutText);

        insp20.CycleMode = 70f;
        insp20.CycleMax = 90f;
        insp20.SetupText = "650";
        insp20.MtbfText = "";       // clear optional MTBF
        insp20.BufferInText = "10";
        Assert.False(insp20.HasError, insp20.Error);
        Assert.Null(st20.Process!.Mtbf);
        Assert.Equal(10, st20.Buffer!.In!.Capacity);

        // ---- Export: station process / buffer blocks carry the inspector edits.
        var exported = editor.BuildScenarioForExport()!;
        var stations = exported.Zones.Single().Lines.Single().Stations;
        var z30 = stations.Single(s => s.Id == "st_30");
        Assert.Equal("normal", z30.Process.CycleTime!.Dist);
        Assert.Equal(30.0, z30.Process.CycleTime.Mean);
        Assert.Equal(4.0, z30.Process.CycleTime.StdDev);
        Assert.Equal(18.0, z30.Process.CycleTime.Min);
        Assert.Equal(35.0, z30.Process.CycleTime.Max);
        Assert.Equal(120.0, z30.Process.Setup);
        Assert.Equal(20000.0, z30.Process.Mtbf);
        Assert.Equal(900.0, z30.Process.Mttr);
        Assert.Equal(0.02, z30.Process.ScrapRate);
        Assert.Equal(6, z30.Buffer!.In!.Capacity);
        Assert.Equal(3, z30.Buffer.Out!.Capacity);

        var z20 = stations.Single(s => s.Id == "st_20");
        Assert.Equal("triangular", z20.Process.CycleTime!.Dist);
        Assert.Equal(55.0, z20.Process.CycleTime.Min);
        Assert.Equal(70.0, z20.Process.CycleTime.Mode);
        Assert.Equal(90.0, z20.Process.CycleTime.Max);
        Assert.Null(z20.Process.CycleTime.Value);
        Assert.Equal(650.0, z20.Process.Setup);
        Assert.Null(z20.Process.Mtbf);
        Assert.Equal(1500.0, z20.Process.Mttr);
        Assert.Equal(0.015, z20.Process.ScrapRate);
        Assert.Equal(10, z20.Buffer!.In!.Capacity);
        Assert.Equal(4, z20.Buffer.Out!.Capacity);

        // ---- Strict JSON round-trip: omitted null optionals stay absent, edited values survive.
        string json = ScenarioV1Json.Serialize(exported);
        using (var doc = JsonDocument.Parse(json))
        {
            var st20Json = doc.RootElement.GetProperty("zones")[0].GetProperty("lines")[0].GetProperty("stations")
                .EnumerateArray().Single(e => e.GetProperty("id").GetString() == "st_20");
            var processJson = st20Json.GetProperty("process");
            Assert.True(processJson.TryGetProperty("cycleTime", out var cycleJson));
            Assert.Equal("triangular", cycleJson.GetProperty("dist").GetString());
            Assert.Equal(55.0, cycleJson.GetProperty("min").GetDouble());
            Assert.Equal(70.0, cycleJson.GetProperty("mode").GetDouble());
            Assert.Equal(90.0, cycleJson.GetProperty("max").GetDouble());
            Assert.Equal(650.0, processJson.GetProperty("setup").GetDouble());
            Assert.False(processJson.TryGetProperty("mtbf", out _)); // cleared → omitted
            Assert.Equal(1500.0, processJson.GetProperty("mttr").GetDouble());
            Assert.Equal(0.015, processJson.GetProperty("scrapRate").GetDouble());
            var bufferJson = st20Json.GetProperty("buffer");
            Assert.Equal(10, bufferJson.GetProperty("in").GetProperty("capacity").GetInt32());
            Assert.Equal(4, bufferJson.GetProperty("out").GetProperty("capacity").GetInt32());
        }

        var reparsed = ScenarioV1Json.Parse(json);
        var remapped = ScenarioV1Mapper.ToPlantLayout(reparsed, editor.Library);
        Assert.True(remapped.IsValid, string.Join("; ", remapped.Issues.Select(i => $"{i.Code}: {i.Message}")));
        Assert.Empty(remapped.Plant.Validate());

        var r30 = remapped.Plant.FindStation("st_30")!;
        Assert.Equal("normal", r30.Process!.CycleTime!.Dist);
        Assert.Equal(30.0, r30.Process.CycleTime.Mean);
        Assert.Equal(4.0, r30.Process.CycleTime.StdDev);
        Assert.Equal(18.0, r30.Process.CycleTime.Min);
        Assert.Equal(35.0, r30.Process.CycleTime.Max);
        Assert.Equal(120.0, r30.Process.Setup);
        Assert.Equal(20000.0, r30.Process.Mtbf);
        Assert.Equal(900.0, r30.Process.Mttr);
        Assert.Equal(0.02, r30.Process.ScrapRate);
        Assert.Equal(6, r30.Buffer!.In!.Capacity);
        Assert.Equal(3, r30.Buffer.Out!.Capacity);

        var r20 = remapped.Plant.FindStation("st_20")!;
        Assert.Equal("triangular", r20.Process!.CycleTime!.Dist);
        Assert.Equal(55.0, r20.Process.CycleTime.Min);
        Assert.Equal(70.0, r20.Process.CycleTime.Mode);
        Assert.Equal(90.0, r20.Process.CycleTime.Max);
        Assert.Equal(650.0, r20.Process.Setup);
        Assert.Null(r20.Process.Mtbf);
        Assert.Equal(1500.0, r20.Process.Mttr);
        Assert.Equal(0.015, r20.Process.ScrapRate);
        Assert.Equal(10, r20.Buffer!.In!.Capacity);
        Assert.Equal(4, r20.Buffer.Out!.Capacity);

        // ---- Export again from the remapped plant: process / buffer blocks are stable.
        var reexported = ScenarioV1Mapper.ToScenario(remapped.Plant);
        string jsonAgain = ScenarioV1Json.Serialize(reexported);
        var parsedAgain = ScenarioV1Json.Parse(jsonAgain);
        var finalPlant = ScenarioV1Mapper.ToPlantLayout(parsedAgain, editor.Library).Plant;
        foreach (string id in new[] { "st_10", "st_20", "st_30", "st_40" })
        {
            var original = remapped.Plant.FindStation(id)!;
            var final = finalPlant.FindStation(id)!;
            Assert.Equal(original.Process!.CycleTime!.Dist, final.Process!.CycleTime!.Dist);
            Assert.Equal(original.Process.CycleTime.Validate(), final.Process.CycleTime.Validate());
            Assert.Equal(original.Process.Setup, final.Process.Setup);
            Assert.Equal(original.Process.Mtbf, final.Process.Mtbf);
            Assert.Equal(original.Process.Mttr, final.Process.Mttr);
            Assert.Equal(original.Process.ScrapRate, final.Process.ScrapRate);
            Assert.Equal(original.Buffer?.In?.Capacity, final.Buffer?.In?.Capacity);
            Assert.Equal(original.Buffer?.Out?.Capacity, final.Buffer?.Out?.Capacity);
        }
        Assert.Equal(10, finalPlant.FindStation("st_20")!.Buffer!.In!.Capacity);
        Assert.Equal(90.0, finalPlant.FindStation("st_20")!.Process!.CycleTime!.Max);

        // Undo the last inspector edit (st_20 inbound buffer 6 → 10): the export reverts only that field.
        undo.Undo();
        Assert.NotNull(editor.StationInspector);
        Assert.Equal("st_20", editor.SelectedStation!.Id);
        Assert.Equal(6, editor.SelectedStation!.Buffer!.In!.Capacity);
        var afterUndo = editor.BuildScenarioForExport()!;
        var undone20 = afterUndo.Zones.Single().Lines.Single().Stations.Single(s => s.Id == "st_20");
        Assert.Equal(6, undone20.Buffer!.In!.Capacity);
        Assert.Equal(4, undone20.Buffer.Out!.Capacity);
        var untouched30 = afterUndo.Zones.Single().Lines.Single().Stations.Single(s => s.Id == "st_30");
        Assert.Equal(90.0, undone20.Process.CycleTime!.Max);
        Assert.Equal(70.0, undone20.Process.CycleTime.Mode);
        Assert.Equal(6, untouched30.Buffer!.In!.Capacity);
        Assert.Equal(3, untouched30.Buffer.Out!.Capacity);
        Assert.Equal(30.0, untouched30.Process.CycleTime!.Mean);
        Assert.Equal(120.0, untouched30.Process.Setup);
    }

    // ---------- localization ----------

    [Fact]
    public void StationInspector_ProcessBufferLocalizationKeys_ExistInBothLanguagesAndXaml()
    {
        string root = FindRepoRoot();
        var en = LoadStrings(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml"));
        var zh = LoadStrings(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.zh-CN.axaml"));
        Assert.Empty(en.Keys.Except(zh.Keys));
        Assert.Empty(zh.Keys.Except(en.Keys));

        string[] keys =
        {
            "PlantFieldProcess", "PlantFieldCycleDist", "PlantFieldCycleValue", "PlantFieldCycleMin", "PlantFieldCycleMax",
            "PlantFieldCycleMode", "PlantFieldCycleMean", "PlantFieldCycleStdDev", "PlantFieldCycleMu", "PlantFieldCycleSigma",
            "PlantFieldCycleSamples", "PlantFieldSetup", "PlantFieldMtbf", "PlantFieldMttr", "PlantFieldScrapRate",
            "PlantFieldBuffer", "PlantFieldBufferUnit", "PlantFieldBufferIn", "PlantFieldBufferOut",
            "PlantOptionalWatermark", "PlantCycleSamplesWatermark", "PlantProcessHint", "PlantBufferHint",
            "TipPlantCycleDist", "TipPlantCycleSamples", "TipPlantBufferIn", "TipPlantBufferOut",
            "PlantErrCycleDistInvalid", "PlantErrCycleFieldNotApplicable", "PlantErrCycleNonNegative", "PlantErrCyclePositive",
            "PlantErrCycleRange", "PlantErrCycleTriangular", "PlantErrCycleSamples", "PlantErrCycleInvalid",
            "PlantErrSetupNonNegative", "PlantErrMtbfPositive", "PlantErrMttrNonNegative", "PlantErrScrapRateRange",
            "PlantErrBufferCapacity"
        };
        foreach (string key in keys)
        {
            Assert.True(en.TryGetValue(key, out var enText) && !string.IsNullOrWhiteSpace(enText), $"Missing EN string '{key}'");
            Assert.True(zh.TryGetValue(key, out var zhText) && !string.IsNullOrWhiteSpace(zhText), $"Missing zh-CN string '{key}'");
        }
        Assert.Equal("PROCESS", en["PlantFieldProcess"]);
        Assert.Equal("工艺与节拍", zh["PlantFieldProcess"]);

        // Every localized key referenced by the inspector XAML (and every Plant* key in the whole window) resolves.
        string xaml = File.ReadAllText(Path.Combine(root, "VirtualPathCore", "Views", "MainWindow.axaml"));
        var used = Regex.Matches(xaml, @"DynamicResource\s+([A-Za-z0-9_]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.All(keys.Where(k => !k.StartsWith("PlantErr", StringComparison.Ordinal)), k => Assert.Contains(k, used));
        foreach (string key in used.Where(k => k.StartsWith("Plant", StringComparison.Ordinal) || k.StartsWith("TipPlant", StringComparison.Ordinal)))
        {
            Assert.True(en.ContainsKey(key), $"MainWindow.axaml references unknown EN key '{key}'");
            Assert.True(zh.ContainsKey(key), $"MainWindow.axaml references unknown zh-CN key '{key}'");
        }

        // The code-behind Enter handler commits all six optional text boxes by name.
        string codeBehind = File.ReadAllText(Path.Combine(root, "VirtualPathCore", "Views", "MainWindow.axaml.cs"));
        foreach (string box in new[] { "StationCycleSamplesBox", "StationSetupBox", "StationMtbfBox", "StationMttrBox", "StationBufferInBox", "StationBufferOutBox" })
        {
            Assert.Contains($"x:Name=\"{box}\"", xaml);
            Assert.Contains($"\"{box}\"", codeBehind);
        }
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new FileNotFoundException("Could not locate the repository root from " + AppContext.BaseDirectory);
    }

    private static Dictionary<string, string> LoadStrings(string path)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in XDocument.Load(path).Descendants().Where(e => e.Name.LocalName == "String"))
        {
            string? key = element.Attribute(x + "Key")?.Value;
            if (key != null) result[key] = element.Value;
        }
        return result;
    }
}
