using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// M8 matching and alignment tests (no UI, no Python): deterministic placeholder → equipment model
/// matching with the acceptance sample set (≥ 80% auto-match), ambiguity / threshold handling,
/// candidate extraction for DXF blocks and IFC components, manual overrides, station creation with
/// CAD positions / rotations plus library footprints, undo, and CAD provenance persistence.
/// </summary>
public class CadPlacementMatcherTests
{
    private static readonly string[] SamplePairs =
    {
        "CNC_VMC850=eq.cnc.vmc850@1.2.0",
        "VMC-850=eq.cnc.vmc850@1.2.0",
        "加工中心=eq.cnc.vmc850@1.2.0",
        "CONVEYOR=eq.conveyor.belt@1.0.0",
        "BELT=eq.conveyor.belt@1.0.0",
        "PALLETIZER=eq.robot.palletizer@1.2.0",
        "WRAPPER=eq.wrapper.stretch@1.0.0",
        "LATHE=eq.cnc.lathe@2.1.0",
        "WASHER=eq.washer.ultrasonic@1.0.0",
        "MARKER=eq.marker.laser@1.0.0",
        "LASER=eq.marker.laser@1.0.0",
        "SORTER=eq.sorter.delta@1.0.0",
        "PACKER=eq.packer.carton@1.0.0",
        "VISION=eq.vision.station@1.0.0",
        "ROBOT_PALLETIZER=eq.robot.palletizer@1.2.0",
        "STRETCH_WRAPPER=eq.wrapper.stretch@1.0.0",
        "ROLLER_CONVEYOR=eq.conveyor.roller@1.0.0",
        "CNC_LATHE=eq.cnc.lathe@2.1.0",
        "EQUIPMENT_CNC_VMC850=eq.cnc.vmc850@1.2.0"
    };

    private static (string Name, string ModelId)[] Pairs(string[] entries)
        => entries.Select(e => e.Split('=')).Select(p => (p[0], p[1])).ToArray();

    private static PlantEditorViewModel NewEditor(out UndoRedoManager undo, PlantLayout? plant = null)
    {
        undo = new UndoRedoManager { RecordingEnabled = true };
        return new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo, plant);
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "vp-cad-align-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void Cleanup(string dir)
    {
        try { Directory.Delete(dir, true); } catch { }
    }

    // ---------- matcher ----------

    [Fact]
    public void Matcher_TenTypicalBlockNames_AutoMatchAtLeast80Percent()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        var sample = Pairs(SamplePairs.Take(10).ToArray());
        int matched = 0;
        foreach (var (name, expected) in sample)
        {
            CadMatchResult result = CadPlacementMatcher.Match(name, library);
            if (result.IsMatched) matched++;
            Assert.True(result.IsMatched, $"Expected '{name}' to match {expected}, got {result.Reason} (score {result.Score:0.###})");
            Assert.Equal(expected, result.ModelId);
            Assert.Equal(CadMatchReasons.Matched, result.Reason);
            Assert.True(result.Confidence >= CadPlacementMatcher.DefaultThreshold);
            Assert.Equal(result.Score, result.Confidence);
            Assert.Equal(expected, result.Model!.Id);
        }
        double rate = matched / (double)sample.Length;
        Assert.True(rate >= 0.8, $"Auto-match rate {rate:P0} is below 80%");
        Assert.Equal(1.0, rate);
    }

    [Fact]
    public void Matcher_ExtendedSampleNames_AllMapToExpectedModels()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        foreach (var (name, expected) in Pairs(SamplePairs))
        {
            CadMatchResult result = CadPlacementMatcher.Match(name, library);
            Assert.True(result.IsMatched, $"Expected '{name}' to match {expected}, got {result.Reason} ({result.Score:0.###})");
            Assert.Equal(expected, result.ModelId);
        }
    }

    [Theory]
    [InlineData("加工中心", "eq.cnc.vmc850@1.2.0")]
    [InlineData("数控车床", "eq.cnc.lathe@2.1.0")]
    [InlineData("输送带", "eq.conveyor.belt@1.0.0")]
    [InlineData("滚筒线", "eq.conveyor.roller@1.0.0")]
    [InlineData("视觉检测", "eq.vision.station@1.0.0")]
    [InlineData("分拣机", "eq.sorter.delta@1.0.0")]
    [InlineData("码垛机器人", "eq.robot.palletizer@1.2.0")]
    [InlineData("缠绕机", "eq.wrapper.stretch@1.0.0")]
    [InlineData("超声波清洗", "eq.washer.ultrasonic@1.0.0")]
    [InlineData("激光打标", "eq.marker.laser@1.0.0")]
    [InlineData("装箱机", "eq.packer.carton@1.0.0")]
    [InlineData("CNC加工中心", "eq.cnc.vmc850@1.2.0")]
    public void Matcher_ChineseAndMixedNames_MapToEquipment(string name, string expected)
    {
        CadMatchResult result = CadPlacementMatcher.Match(name, EquipmentLibrary.LoadDefault());
        Assert.True(result.IsMatched, $"'{name}' → {result.Reason} ({result.Score:0.###})");
        Assert.Equal(expected, result.ModelId);
    }

    [Fact]
    public void Matcher_RollerQualifier_BeatsBeltAlias()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        Assert.Equal("eq.conveyor.belt@1.0.0", CadPlacementMatcher.Match("CONVEYOR", library).ModelId);
        Assert.Equal("eq.conveyor.belt@1.0.0", CadPlacementMatcher.Match("BELT_CONVEYOR", library).ModelId);
        Assert.Equal("eq.conveyor.roller@1.0.0", CadPlacementMatcher.Match("ROLLER", library).ModelId);
        Assert.Equal("eq.conveyor.roller@1.0.0", CadPlacementMatcher.Match("ROLLER_CONVEYOR", library).ModelId);
        Assert.Equal("eq.conveyor.roller@1.0.0", CadPlacementMatcher.Match("CONVEYOR_ROLLER", library).ModelId);
        Assert.Equal("eq.conveyor.roller@1.0.0", CadPlacementMatcher.Match("滚筒输送线", library).ModelId);
    }

    [Fact]
    public void Matcher_AmbiguousToken_ReturnsNullWithReasonAndCandidates()
    {
        CadMatchResult result = CadPlacementMatcher.Match("CNC", EquipmentLibrary.LoadDefault());

        Assert.False(result.IsMatched);
        Assert.Null(result.Model);
        Assert.Null(result.ModelId);
        Assert.Equal(CadMatchReasons.Ambiguous, result.Reason);
        Assert.True(result.Score >= CadPlacementMatcher.DefaultThreshold);
        Assert.True(result.Margin < CadPlacementMatcher.DefaultAmbiguityMargin);
        Assert.True(result.Candidates.Count >= 2);
        Assert.Equal(result.Candidates[0].Score, result.Candidates[1].Score);
        // Library order breaks the tie deterministically: lathe (index 7) comes before vmc850 (index 8).
        Assert.Equal("eq.cnc.lathe@2.1.0", result.Candidates[0].ModelId);
        Assert.Equal("eq.cnc.vmc850@1.2.0", result.Candidates[1].ModelId);
    }

    [Fact]
    public void Matcher_UnmatchedInputs_ReturnNullWithStableReasons()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();

        CadMatchResult unknown = CadPlacementMatcher.Match("UNKNOWN_WIDGET", library);
        Assert.False(unknown.IsMatched);
        Assert.Equal(CadMatchReasons.BelowThreshold, unknown.Reason);
        Assert.Null(unknown.ModelId);
        Assert.Empty(unknown.Candidates);

        CadMatchResult generic = CadPlacementMatcher.Match("EQUIPMENT", library);
        Assert.False(generic.IsMatched);
        Assert.Equal(CadMatchReasons.NoTokens, generic.Reason);

        CadMatchResult blank = CadPlacementMatcher.Match("   ", library);
        Assert.False(blank.IsMatched);
        Assert.Equal(CadMatchReasons.NoTokens, blank.Reason);

        CadMatchResult emptyLibrary = CadPlacementMatcher.Match("CNC_VMC850", new EquipmentLibrary());
        Assert.False(emptyLibrary.IsMatched);
        Assert.Equal(CadMatchReasons.EmptyLibrary, emptyLibrary.Reason);

        CadMatchResult nullLibrary = CadPlacementMatcher.Match("CNC_VMC850", null);
        Assert.False(nullLibrary.IsMatched);
        Assert.Equal(CadMatchReasons.EmptyLibrary, nullLibrary.Reason);
    }

    [Fact]
    public void Matcher_Threshold_AndAmbiguityMargin_AreConfigurable()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        CadMatchResult normal = CadPlacementMatcher.Match("MACHINING_CENTER", library);
        Assert.True(normal.IsMatched);
        Assert.Equal("eq.cnc.vmc850@1.2.0", normal.ModelId);
        Assert.Equal(0.85, normal.Score, 3);

        CadMatchResult strict = CadPlacementMatcher.Match("MACHINING_CENTER", library, threshold: 0.9);
        Assert.False(strict.IsMatched);
        Assert.Equal(CadMatchReasons.BelowThreshold, strict.Reason);
        Assert.Equal(0.85, strict.Score, 3);

        // "MACHINING" + "CENTER" alone wins by 0.40; demanding a wider margin turns it ambiguous.
        CadMatchResult wideMargin = CadPlacementMatcher.Match("MACHINING_CENTER", library, ambiguityMargin: 0.45);
        Assert.False(wideMargin.IsMatched);
        Assert.Equal(CadMatchReasons.Ambiguous, wideMargin.Reason);
    }

    [Fact]
    public void Matcher_TypeAttributes_HelpWhenBlockNameIsGeneric_ButTagAttributesAreIgnored()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();

        var withType = new CadBlockPlaceholder
        {
            BlockName = "BLOCK_A",
            Attributes = new Dictionary<string, string> { ["EQ_TYPE"] = "CONVEYOR" }
        };
        CadMatchResult byType = CadPlacementMatcher.Match(withType, library);
        Assert.True(byType.IsMatched);
        Assert.Equal("eq.conveyor.belt@1.0.0", byType.ModelId);

        var withModel = new CadBlockPlaceholder
        {
            BlockName = "BLOCK_B",
            Attributes = new Dictionary<string, string> { ["MODEL_NAME"] = "ROLLER_CONVEYOR" }
        };
        Assert.Equal("eq.conveyor.roller@1.0.0", CadPlacementMatcher.Match(withModel, library).ModelId);

        var withClass = new CadBlockPlaceholder
        {
            BlockName = "BLOCK_C",
            Attributes = new Dictionary<string, string> { ["EQUIPMENT_CLASS"] = "WRAPPER" }
        };
        Assert.Equal("eq.wrapper.stretch@1.0.0", CadPlacementMatcher.Match(withClass, library).ModelId);

        // Tag / reference attributes do not contribute tokens.
        var withTagOnly = new CadBlockPlaceholder
        {
            BlockName = "BLOCK_D",
            Attributes = new Dictionary<string, string> { ["EQ_TAG"] = "CNC-01", ["HANDLE_REF"] = "CONVEYOR" }
        };
        CadMatchResult byTag = CadPlacementMatcher.Match(withTagOnly, library);
        Assert.False(byTag.IsMatched);
        Assert.Equal(CadMatchReasons.NoTokens, byTag.Reason);
        Assert.Empty(byTag.Candidates);
    }

    [Fact]
    public void Matcher_BlockPlaceholderAndComponentNode_Overloads_UseNameClassAndAttributes()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();

        var block = new CadBlockPlaceholder { BlockName = "CNC_VMC850", Attributes = new Dictionary<string, string> { ["EQ_TAG"] = "CNC-01" } };
        Assert.Equal("eq.cnc.vmc850@1.2.0", CadPlacementMatcher.Match(block, library).ModelId);

        var dxfNode = new CadNode { Id = "insert:1", Name = "STRETCH_WRAPPER", Kind = CadNodeKinds.Placeholder };
        Assert.Equal("eq.wrapper.stretch@1.0.0", CadPlacementMatcher.Match(dxfNode, library).ModelId);

        var ifcNode = new CadNode { Id = "prod:1", Name = "VMC-850", Kind = CadNodeKinds.Component, ClassName = "IfcBuildingElementProxy" };
        CadMatchResult ifc = CadPlacementMatcher.Match(ifcNode, library);
        Assert.True(ifc.IsMatched);
        Assert.Equal("eq.cnc.vmc850@1.2.0", ifc.ModelId);

        var ifcWall = new CadNode { Id = "prod:2", Name = "Wall 1", Kind = CadNodeKinds.Component, ClassName = "IfcWall" };
        Assert.False(CadPlacementMatcher.Match(ifcWall, library).IsMatched);
    }

    [Fact]
    public void Matcher_ScoringIsDeterministic_AndRankedDescending()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        CadMatchResult first = CadPlacementMatcher.Match("CNC_VMC850", library);
        CadMatchResult second = CadPlacementMatcher.Match("CNC_VMC850", library);

        Assert.Equal(first.ModelId, second.ModelId);
        Assert.Equal(first.Score, second.Score);
        Assert.Equal(first.Reason, second.Reason);
        Assert.Equal(first.Candidates.Select(c => c.ModelId), second.Candidates.Select(c => c.ModelId));
        Assert.Equal(1.0, first.Score, 6);
        Assert.Equal(1.0, first.Confidence, 6);
        Assert.True(first.Margin >= 0.15);
        Assert.True(first.Candidates.Zip(first.Candidates.Skip(1), (a, b) => a.Score >= b.Score).All(x => x));
        Assert.Equal("eq.cnc.vmc850@1.2.0", first.Candidates[0].ModelId);
        Assert.Equal("CNC Vertical Machining Center VMC850", first.Candidates[0].ModelName);
        Assert.Equal("100%", CadPlacementMatcher.FormatConfidence(first.Confidence));
        Assert.Equal("71%", CadPlacementMatcher.FormatConfidence(0.714));
    }

    [Theory]
    [InlineData("CNC_VMC850", new[] { "cnc", "vmc", "850" })]
    [InlineData("VMC-850", new[] { "vmc", "850" })]
    [InlineData("  Conveyor Belt 2 ", new[] { "conveyor", "belt", "2" })]
    [InlineData("加工中心", new[] { "加工中心" })]
    [InlineData("CNC加工中心", new[] { "cnc", "加工中心" })]
    [InlineData("EQ.CNC.LATHE@2.1.0", new[] { "eq", "cnc", "lathe", "2", "1", "0" })]
    [InlineData("", new string[0])]
    public void Tokenize_SplitsOnSeparatorsAndLetterDigitBoundaries(string text, string[] expected)
        => Assert.Equal(expected, CadPlacementMatcher.Tokenize(text).ToArray());

    // ---------- candidates ----------

    private static CadImportResult SampleBlockResult(string path = @"C:\cad\cell.dxf") => CadSynthetic.Dxf(
        path,
        new[]
        {
            ("CNC_VMC850", new CadVec3(2500, 0, -3000), 90.0, (Dictionary<string, string>?)new Dictionary<string, string> { ["EQ_TAG"] = "CNC-01" }),
            ("CONVEYOR", new CadVec3(6500, 0, -3000), 0.0, null),
            ("MYSTERY_WIDGET", new CadVec3(9000, 0, -3000), 180.0, null)
        });

    [Fact]
    public void Candidates_FromDxf_UseBlockPlaceholders()
    {
        CadImportResult result = SampleBlockResult();
        var candidates = CadPlacementCandidates.FromImportResult(result);

        Assert.Equal(3, candidates.Count);
        Assert.Equal(3, CadPlacementCandidates.CountPlaceholders(result));
        var first = candidates[0];
        Assert.Equal("dxf-block", first.Kind);
        Assert.True(first.IsBlock);
        Assert.Equal("CNC_VMC850", first.SourceName);
        Assert.Equal("EQUIPMENT", first.Layer);
        Assert.Equal("insert:H100", first.NodeId);
        Assert.Equal("H100", first.Handle);
        Assert.Equal(new CadVec3(2500, 0, -3000), first.Position);
        Assert.Equal(90.0, first.RotationDeg);
        Assert.Equal("CNC-01", first.Attributes["EQ_TAG"]);
        Assert.Equal(1, candidates[1].Index);
        Assert.Equal(180.0, candidates[2].RotationDeg);
        Assert.Empty(CadPlacementCandidates.FromImportResult(null));
    }

    [Fact]
    public void Candidates_FromIfc_UseComponentNodesBoundingBoxCenter()
    {
        CadImportResult result = CadSynthetic.Ifc(
            @"C:\cad\hall.ifc",
            new[]
            {
                ("CNC_VMC850", "IfcBuildingElementProxy", new CadVec3(1000, 0, 2000), new CadVec3(3400, 2400, 4200)),
                ("STRETCH_WRAPPER", "IfcBuildingElementProxy", new CadVec3(5000, 100, 1000), new CadVec3(7000, 2300, 3000)),
                ("IfcWall-1", "IfcWall", new CadVec3(0, 0, 0), new CadVec3(1000, 2400, 200))
            },
            warnings: new[] { "sample" });

        var candidates = CadPlacementCandidates.FromImportResult(result);

        Assert.Equal(3, candidates.Count);
        Assert.All(candidates, c => Assert.Equal("ifc-component", c.Kind));
        Assert.Equal("CNC_VMC850", candidates[0].SourceName);
        Assert.Equal("IfcBuildingElementProxy", candidates[0].ClassName);
        Assert.Equal(new CadVec3(2200, 0, 3100), candidates[0].Position);
        Assert.Equal(0.0, candidates[0].RotationDeg);
        Assert.Equal(new CadVec3(6000, 100, 2000), candidates[1].Position);
        Assert.Equal("IfcWall", candidates[2].ClassName);
    }

    // ---------- alignment view model ----------

    [Fact]
    public void AlignmentViewModel_ListsEveryPlaceholder_PreselectsMatches_AndReportsCounts()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        CadImportResult result = CadSynthetic.Dxf(
            @"C:\cad\plant.dxf",
            new[]
            {
                ("CNC_VMC850", new CadVec3(2500, 0, -3000), 90.0, (Dictionary<string, string>?)new Dictionary<string, string> { ["EQ_TAG"] = "CNC-01" }),
                ("CONVEYOR", new CadVec3(6500, 0, -3000), 0.0, null),
                ("MYSTERY_WIDGET", new CadVec3(9000, 0, -3000), 0.0, null),
                ("CNC", new CadVec3(12000, 0, -3000), 0.0, null)
            });

        var vm = new CadAlignmentViewModel(result, library);

        Assert.Equal(4, vm.TotalCount);
        Assert.Equal(4, vm.Rows.Count);
        Assert.True(vm.HasRows);
        Assert.False(vm.HasNoRows);
        Assert.Equal("plant.dxf", vm.SourceLabel);
        Assert.Equal("plant.dxf · DXF", vm.SourceSummaryLine);

        CadAlignmentRowViewModel row0 = vm.Rows[0];
        Assert.Equal("CNC_VMC850", row0.SourceName);
        Assert.Equal("DXF block", row0.KindLabel);
        Assert.Equal("Layer EQUIPMENT · EQ_TAG=CNC-01", row0.SourceDetail);
        Assert.Equal("X 2500 · Y 0 · Z -3000 mm", row0.PositionText);
        Assert.Equal("90°", row0.RotationText);
        Assert.True(row0.IsMatched);
        Assert.True(row0.IsAutoMatched);
        Assert.False(row0.IsManualOverride);
        Assert.False(row0.ShowUnmatchedBadge);
        Assert.Equal("Auto-matched", row0.StatusText);
        Assert.Equal("eq.cnc.vmc850@1.2.0", row0.SelectedModelId);
        Assert.Equal("100%", row0.ConfidenceText);
        Assert.Equal(100.0, row0.ConfidencePercent);
        Assert.Equal(library.Models.Count + 1, row0.ModelOptions.Count);
        Assert.True(row0.ModelOptions[0].IsUnmatched);
        Assert.Equal("Unmatched", row0.ModelOptions[0].Label);
        Assert.Contains(row0.ModelOptions, o => o.ModelId == "eq.cnc.vmc850@1.2.0");

        Assert.Equal("eq.conveyor.belt@1.0.0", vm.Rows[1].SelectedModelId);
        Assert.True(vm.Rows[1].IsAutoMatched);

        CadAlignmentRowViewModel unmatched = vm.Rows[2];
        Assert.False(unmatched.IsMatched);
        Assert.Null(unmatched.SelectedModelId);
        Assert.True(unmatched.ShowUnmatchedBadge);
        Assert.False(unmatched.HasConfidence);
        Assert.Equal("Unmatched (low score)", unmatched.StatusText);
        Assert.Equal("0%", unmatched.ConfidenceText);

        CadAlignmentRowViewModel ambiguous = vm.Rows[3];
        Assert.False(ambiguous.IsMatched);
        Assert.Equal("Unmatched (ambiguous)", ambiguous.StatusText);
        Assert.True(ambiguous.HasConfidence);

        Assert.Equal(2, vm.MatchedCount);
        Assert.Equal(2, vm.UnmatchedCount);
        Assert.Equal(2, vm.AutoMatchedCount);
        Assert.Equal(0.5, vm.AutoMatchRate, 6);
        Assert.True(vm.CanApply);
        Assert.True(vm.ApplyCommand.CanExecute(null));
        Assert.Equal("4 placeholder(s) · 2 matched · 2 unmatched", vm.CountsText);
        Assert.Equal("Auto-match: 2 of 4 (50%)", vm.AutoMatchText);
        Assert.False(vm.HasStatusText);
        Assert.False(vm.HasApplyResult);
    }

    [Fact]
    public void AlignmentViewModel_SampleSet_AutoMatchesAtLeast80Percent()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        var names = Pairs(SamplePairs.Take(10).ToArray());
        var blocks = names.Select((pair, i) => (pair.Name, new CadVec3(2000 + i * 4000, 0, 0), 0.0, (Dictionary<string, string>?)null)).ToArray();
        CadImportResult result = CadSynthetic.Dxf(@"C:\cad\sample.dxf", blocks);

        var vm = new CadAlignmentViewModel(result, library);

        Assert.Equal(10, vm.TotalCount);
        Assert.True(vm.AutoMatchRate >= 0.8, $"Auto-match rate {vm.AutoMatchRate:P0} below 80%");
        Assert.Equal(10, vm.AutoMatchedCount);
        for (int i = 0; i < names.Length; i++)
            Assert.Equal(names[i].ModelId, vm.Rows[i].SelectedModelId);
    }

    [Fact]
    public void AlignmentViewModel_ManualOverrides_UpdateCountsAndStatus()
    {
        var vm = new CadAlignmentViewModel(SampleBlockResult(), EquipmentLibrary.LoadDefault());
        CadAlignmentRowViewModel mystery = vm.Rows[2];
        Assert.False(mystery.IsMatched);

        // Choose a model for the previously unmatched row.
        Assert.True(vm.SelectModel(2, "eq.conveyor.roller@1.0.0"));
        Assert.True(mystery.IsMatched);
        Assert.True(mystery.IsManualOverride);
        Assert.False(mystery.IsAutoMatched);
        Assert.False(mystery.ShowUnmatchedBadge);
        Assert.Equal("Manual", mystery.StatusText);
        Assert.Equal(3, vm.MatchedCount);
        Assert.Equal(0, vm.UnmatchedCount);
        Assert.Equal(2, vm.AutoMatchedCount);
        Assert.Equal("3 placeholder(s) · 3 matched · 0 unmatched", vm.CountsText);

        // Clear an auto-matched row.
        Assert.True(vm.SelectModel(0, null));
        Assert.False(vm.Rows[0].IsMatched);
        Assert.Equal("Unmatched", vm.Rows[0].StatusText);
        Assert.Equal(2, vm.MatchedCount);
        Assert.Equal(1, vm.UnmatchedCount);
        Assert.Equal(1, vm.AutoMatchedCount);

        // Unknown model ids / out-of-range rows are rejected without changing the selection.
        Assert.False(vm.SelectModel(1, "eq.does.not.exist@1.0.0"));
        Assert.False(vm.SelectModel(99, null));
        Assert.False(vm.SelectModel(-1, null));
        Assert.Equal("eq.conveyor.belt@1.0.0", vm.Rows[1].SelectedModelId);

        // Selections expose the current choice per row.
        var selections = vm.GetSelections();
        Assert.Equal(3, selections.Count);
        Assert.Null(selections[0].ModelId);
        Assert.Equal("eq.conveyor.belt@1.0.0", selections[1].ModelId);
        Assert.Equal("eq.conveyor.roller@1.0.0", selections[2].ModelId);
    }

    [Fact]
    public void AlignmentViewModel_AllUnmatched_CannotApply()
    {
        CadImportResult result = CadSynthetic.Dxf(@"C:\cad\unknown.dxf",
            new[] { ("MYSTERY_WIDGET", new CadVec3(0, 0, 0), 0.0, (Dictionary<string, string>?)null) });
        var vm = new CadAlignmentViewModel(result, EquipmentLibrary.LoadDefault());

        Assert.Equal(1, vm.TotalCount);
        Assert.Equal(0, vm.MatchedCount);
        Assert.False(vm.CanApply);
        Assert.False(vm.ApplyCommand.CanExecute(null));
        Assert.Null(vm.ApplyResult);
    }

    [Fact]
    public void AlignmentViewModel_WithoutApplyDelegate_ReportsFailureAndDoesNotClaimSuccess()
    {
        var vm = new CadAlignmentViewModel(SampleBlockResult(), EquipmentLibrary.LoadDefault());
        int appliedEvents = 0;
        vm.Applied += _ => appliedEvents++;

        vm.ApplyCommand.Execute(null);

        Assert.NotNull(vm.ApplyResult);
        Assert.False(vm.ApplyResult!.Applied);
        Assert.False(string.IsNullOrWhiteSpace(vm.ApplyResult.FailureMessage));
        Assert.True(vm.HasStatusText);
        Assert.Equal(vm.ApplyResult.FailureMessage, vm.StatusText);
        Assert.Equal(1, appliedEvents);
    }

    // ---------- alignment applied to the plant ----------

    [Fact]
    public void Alignment_ApplyToPlant_CreatesStationsWithCadTransformsAndModelFootprints_Undoable()
    {
        var editor = NewEditor(out var undo);
        CadImportResult result = SampleBlockResult();
        CadImportApplyResult imported = editor.ApplyCadImport(result, CadImportTarget.NewZone(), "Cell A");
        Assert.Equal("zone_1", imported.ZoneId);
        Assert.Equal("line_1", imported.LineId);
        Assert.True(imported.PlantCreated);
        Assert.True(imported.ZoneCreated);
        int changesBefore = 0;
        editor.PlantChanged += () => changesBefore++;

        CadAlignmentViewModel vm = editor.CreateCadAlignmentViewModel(result);
        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(2, vm.MatchedCount);

        // Manual override: MYSTERY_WIDGET becomes a roller conveyor; CONVEYOR is left unmatched.
        Assert.True(vm.SelectModel(2, "eq.conveyor.roller@1.0.0"));
        Assert.True(vm.SelectModel(1, null));
        Assert.Equal(2, vm.MatchedCount);
        Assert.Equal(1, vm.UnmatchedCount);

        CadAlignmentApplyResult? eventResult = null;
        vm.Applied += r => eventResult = r;
        vm.ApplyCommand.Execute(null);

        CadAlignmentApplyResult applied = vm.ApplyResult!;
        Assert.True(applied.Applied);
        Assert.Same(applied, eventResult);
        Assert.Equal("line_1", applied.LineId);
        Assert.Equal("zone_1", applied.ZoneId);
        Assert.Equal(new[] { "st_10", "st_20" }, applied.AddedStationIds.ToArray());
        Assert.Equal(2, applied.AddedCount);
        var skipped = Assert.Single(applied.Skipped);
        Assert.Equal("CONVEYOR", skipped.SourceName);
        Assert.Equal("unmatched", skipped.Reason);
        Assert.Equal(1, changesBefore);
        Assert.Equal("Aligned CAD placeholders: 2 station(s) added, 1 skipped.", vm.StatusText);
        Assert.Equal(vm.StatusText, editor.StatusText);
        Assert.True(vm.HasApplyResult);

        PlantLine line = editor.Plant!.Zones.Single().Lines.Single();
        Assert.Equal(2, line.Stations.Count);

        PlantStation vmc = line.Stations[0];
        Assert.Equal("st_10", vmc.Id);
        Assert.Equal("CNC Vertical Machining Center VMC850", vmc.Name);
        Assert.Equal("eq.cnc.vmc850@1.2.0", vmc.ModelId);
        Assert.Equal(2500f, vmc.Transform.Pos.X);
        Assert.Equal(0f, vmc.Transform.Pos.Y);
        Assert.Equal(-3000f, vmc.Transform.Pos.Z);
        Assert.Equal(90f, vmc.Transform.RotY);
        Assert.Equal(1f, vmc.Transform.Scale);
        Assert.Equal(2400f, vmc.Footprint.Width);
        Assert.Equal(2200f, vmc.Footprint.Depth);
        Assert.Equal(1000f, vmc.Footprint.Clearance);
        Assert.Empty(vmc.Equipment);

        PlantStation roller = line.Stations[1];
        Assert.Equal("st_20", roller.Id);
        Assert.Equal("Roller Conveyor", roller.Name);
        Assert.Equal("eq.conveyor.roller@1.0.0", roller.ModelId);
        Assert.Equal(9000f, roller.Transform.Pos.X);
        Assert.Equal(0f, roller.Transform.Pos.Y);
        Assert.Equal(-3000f, roller.Transform.Pos.Z);
        Assert.Equal(180f, roller.Transform.RotY);
        Assert.Equal(3000f, roller.Footprint.Width);
        Assert.Equal(1000f, roller.Footprint.Depth);
        Assert.Equal(600f, roller.Footprint.Clearance);

        // The first added station becomes the selection (inspector opens on it).
        Assert.Equal("st_10", editor.SelectedNode!.Id);
        Assert.Same(vmc, editor.SelectedStation);
        // The aligned line stays the CAD import target for re-runs.
        Assert.Equal("line_1", editor.LastCadImportLineId);

        // Plenty of space between the two stations → geometry service reports no layout violations.
        Assert.Empty(PlantGeometryService.QueryOverlaps(editor.Plant));

        // Apply is a single undo step: undo removes both stations but keeps the imported line.
        undo.Undo();
        PlantLine afterUndo = editor.Plant!.Zones.Single().Lines.Single();
        Assert.Equal("line_1", editor.SelectedNode!.Id);
        Assert.Empty(afterUndo.Stations);
        Assert.Empty(editor.Plant.EnumerateStations());
        Assert.NotNull(editor.Plant.CadSource);
        undo.Redo();
        PlantLine afterRedo = editor.Plant!.Zones.Single().Lines.Single();
        Assert.Equal(new[] { "st_10", "st_20" }, afterRedo.Stations.Select(s => s.Id).ToArray());
        Assert.Equal("st_10", editor.SelectedNode!.Id);
    }

    [Fact]
    public void Alignment_ApplyToPlant_IfcComponents_UseBoundingBoxFloorCenter()
    {
        var editor = NewEditor(out _);
        CadImportResult result = CadSynthetic.Ifc(
            @"C:\cad\hall.ifc",
            new[]
            {
                ("CNC_VMC850", "IfcBuildingElementProxy", new CadVec3(1000, 0, 2000), new CadVec3(3400, 2400, 4200)),
                ("STRETCH_WRAPPER", "IfcBuildingElementProxy", new CadVec3(5000, 100, 1000), new CadVec3(7000, 2300, 3000)),
                ("IfcWall-1", "IfcWall", new CadVec3(0, 0, 0), new CadVec3(1000, 2400, 200))
            });
        editor.ApplyCadImport(result, CadImportTarget.NewZone(), "IFC Hall");

        CadAlignmentViewModel vm = editor.CreateCadAlignmentViewModel(result);
        Assert.Equal(3, vm.TotalCount);
        Assert.Equal(2, vm.MatchedCount);
        Assert.Equal("IFC component", vm.Rows[0].KindLabel);
        Assert.Equal("IFC component · IfcBuildingElementProxy", vm.Rows[0].SourceDetail);
        Assert.Equal(1, vm.UnmatchedCount);
        Assert.Equal(3, CadPlacementCandidates.CountPlaceholders(result));

        vm.ApplyCommand.Execute(null);

        CadAlignmentApplyResult applied = vm.ApplyResult!;
        Assert.True(applied.Applied);
        Assert.Equal(2, applied.AddedCount);
        var skipped = Assert.Single(applied.Skipped);
        Assert.Equal("IfcWall-1", skipped.SourceName);
        Assert.Equal("unmatched", skipped.Reason);

        var stations = editor.Plant!.EnumerateStations().ToList();
        Assert.Equal(2, stations.Count);
        Assert.Equal("eq.cnc.vmc850@1.2.0", stations[0].ModelId);
        Assert.Equal(2200f, stations[0].Transform.Pos.X);
        Assert.Equal(0f, stations[0].Transform.Pos.Y);
        Assert.Equal(3100f, stations[0].Transform.Pos.Z);
        Assert.Equal(0f, stations[0].Transform.RotY);
        Assert.Equal(2400f, stations[0].Footprint.Width);
        Assert.Equal("eq.wrapper.stretch@1.0.0", stations[1].ModelId);
        Assert.Equal(6000f, stations[1].Transform.Pos.X);
        Assert.Equal(100f, stations[1].Transform.Pos.Y);
        Assert.Equal(2000f, stations[1].Transform.Pos.Z);
        Assert.Equal(2000f, stations[1].Footprint.Width);
        Assert.Equal(1000f, stations[1].Footprint.Clearance);
    }

    [Fact]
    public void Alignment_ReRunOnLastImportLine_AppendsStationsWithUniqueNames()
    {
        var editor = NewEditor(out _);
        CadImportResult result = SampleBlockResult();
        editor.ApplyCadImport(result, CadImportTarget.NewZone(), "Cell A");

        CadAlignmentViewModel first = editor.CreateCadAlignmentViewModel(result);
        Assert.True(first.SelectModel(1, null));
        Assert.True(first.SelectModel(2, null));
        first.ApplyCommand.Execute(null);
        Assert.True(first.ApplyResult!.Applied);
        Assert.Equal(1, first.ApplyResult.AddedCount);

        // Re-run alignment (e.g. button "Align CAD placeholders..."): stations are appended to the same line.
        CadAlignmentViewModel second = editor.CreateCadAlignmentViewModel(result);
        Assert.True(second.SelectModel(1, null));
        Assert.True(second.SelectModel(2, null));
        second.ApplyCommand.Execute(null);

        Assert.True(second.ApplyResult!.Applied);
        PlantLine line = editor.Plant!.Zones.Single().Lines.Single();
        Assert.Equal(new[] { "st_10", "st_20" }, line.Stations.Select(s => s.Id).ToArray());
        Assert.Equal("CNC Vertical Machining Center VMC850", line.Stations[0].Name);
        Assert.Equal("CNC Vertical Machining Center VMC850 2", line.Stations[1].Name);
        Assert.Equal(new[] { 2500f, 2500f }, line.Stations.Select(s => s.Transform.Pos.X).ToArray());
    }

    [Fact]
    public void Alignment_WithoutPlantOrTargetLine_FailsGracefully()
    {
        CadImportResult result = SampleBlockResult();
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();

        var editor = NewEditor(out _);
        CadAlignmentViewModel noPlantVm = editor.CreateCadAlignmentViewModel(result);
        Assert.Equal(2, noPlantVm.MatchedCount);
        noPlantVm.ApplyCommand.Execute(null);
        Assert.False(noPlantVm.ApplyResult!.Applied);
        Assert.Contains("no plant", noPlantVm.ApplyResult.FailureMessage, StringComparison.OrdinalIgnoreCase);
        Assert.True(noPlantVm.HasStatusText);

        // Plant exists but no CAD line was imported and nothing is selected → no target line.
        editor.AddZone();
        CadAlignmentApplyResult direct = editor.ApplyCadAlignment(noPlantVm.GetSelections(), "line_missing");
        Assert.False(direct.Applied);
        Assert.Contains("No target line", direct.FailureMessage);
        Assert.Empty(editor.Plant!.EnumerateStations());
        Assert.True(editor.HasStatusText);

        // Invalid selection list is rejected without mutating the plant.
        PlantEditorViewModel fresh = NewEditor(out _);
        CadAlignmentApplyResult noPlant = fresh.ApplyCadAlignment(noPlantVm.GetSelections());
        Assert.False(noPlant.Applied);
        Assert.Contains("no plant", noPlant.FailureMessage, StringComparison.OrdinalIgnoreCase);

        // Unmatched-only selections report skipped rows and apply nothing.
        var editor2 = NewEditor(out _);
        CadImportApplyResult imported = editor2.ApplyCadImport(result, CadImportTarget.NewZone(), "Cell");
        var unmatchedOnly = new List<CadAlignmentSelection>
        {
            new(CadPlacementCandidates.FromImportResult(result)[2], null),
            new(CadPlacementCandidates.FromImportResult(result)[2], "eq.unknown@1.0.0")
        };
        CadAlignmentApplyResult none = editor2.ApplyCadAlignment(unmatchedOnly, imported.LineId);
        Assert.False(none.Applied);
        Assert.Equal(new[] { "unmatched", "unknown_model" }, none.Skipped.Select(s => s.Reason).ToArray());
        Assert.Empty(editor2.Plant!.EnumerateStations());
        Assert.Contains("No CAD placeholder was aligned", none.FailureMessage);
    }

    [Fact]
    public void AlignmentApplier_BuildsStationsPure_SkipsInvalidSelections_AndDeduplicatesNames()
    {
        EquipmentLibrary library = EquipmentLibrary.LoadDefault();
        var candidates = CadPlacementCandidates.FromImportResult(SampleBlockResult());
        var selections = new[]
        {
            new CadAlignmentSelection(candidates[0], "eq.cnc.vmc850@1.2.0"),
            new CadAlignmentSelection(candidates[0], null),
            new CadAlignmentSelection(candidates[0], "eq.unknown.model@1.0.0"),
            new CadAlignmentSelection(new CadPlacementCandidate
            {
                Index = 9,
                SourceName = "BadPosition",
                Position = new CadVec3(float.NaN, 0, 0)
            }, "eq.conveyor.belt@1.0.0"),
            new CadAlignmentSelection(candidates[1], "eq.cnc.vmc850@1.2.0"),
            new CadAlignmentSelection(candidates[1], "eq.vision.station@1.0.0")
        };

        CadAlignmentBuildResult build = CadAlignmentApplier.BuildStations(
            selections, library, new[] { "CNC Vertical Machining Center VMC850", "", "  " });

        Assert.Equal(3, build.Stations.Count);
        Assert.Equal("CNC Vertical Machining Center VMC850 2", build.Stations[0].Name);
        Assert.Equal("", build.Stations[0].Id); // PlantLayout.AddStation assigns st_N0
        Assert.Equal("eq.cnc.vmc850@1.2.0", build.Stations[0].ModelId);
        Assert.Equal("CNC Vertical Machining Center VMC850 3", build.Stations[1].Name);
        Assert.Equal("eq.cnc.vmc850@1.2.0", build.Stations[1].ModelId);
        Assert.Equal("Vision Inspection Station", build.Stations[2].Name);
        Assert.Equal("eq.vision.station@1.0.0", build.Stations[2].ModelId);
        Assert.Equal(1200f, build.Stations[2].Footprint.Width);
        Assert.Equal(800f, build.Stations[2].Footprint.Clearance);

        Assert.Equal(3, build.Skipped.Count);
        Assert.Equal(new[] { "unmatched", "unknown_model", "invalid_position" }, build.Skipped.Select(s => s.Reason).ToArray());
        Assert.Equal(new[] { 0, 0, 9 }, build.Skipped.Select(s => s.Index).ToArray());

        // Empty input never throws.
        Assert.Empty(CadAlignmentApplier.BuildStations(null, library).Stations);
        Assert.Empty(CadAlignmentApplier.BuildStations(Array.Empty<CadAlignmentSelection>(), null).Stations);

        // Deterministic helper.
        Assert.Equal("A", CadAlignmentApplier.UniqueName(null, "A"));
        Assert.Equal("A 2", CadAlignmentApplier.UniqueName(new[] { "a" }, "A"));
        Assert.Equal("A 3", CadAlignmentApplier.UniqueName(new[] { "A", "A 2" }, "A"));
    }

    [Fact]
    public void AlignmentViewModel_NonFiniteRotation_DefaultsToZero()
    {
        var candidate = new CadPlacementCandidate
        {
            Index = 0,
            SourceName = "CONVEYOR",
            Position = new CadVec3(100, 0, 200),
            RotationDeg = double.NaN
        };
        CadAlignmentBuildResult build = CadAlignmentApplier.BuildStations(
            new[] { new CadAlignmentSelection(candidate, "eq.conveyor.belt@1.0.0") },
            EquipmentLibrary.LoadDefault());
        PlantStation station = Assert.Single(build.Stations);
        Assert.Equal(0f, station.Transform.RotY);
        Assert.Equal(100f, station.Transform.Pos.X);
        Assert.Equal(200f, station.Transform.Pos.Z);
    }

    // ---------- provenance persistence ----------

    [Fact]
    public void CadSource_IsPersistedInPlantJsonAndProjectFile_RoundTrip()
    {
        string dir = TempDir();
        try
        {
            var editor = NewEditor(out _);
            CadImportResult result = SampleBlockResult(path: @"C:\drawings\cell.dxf");
            editor.ApplyCadImport(result, CadImportTarget.NewZone(), "Cell A");
            PlantLayout plant = editor.Plant!;

            Assert.NotNull(plant.CadSource);
            string plantPath = Path.Combine(dir, "plant.json");
            PlantLayoutJson.Save(plantPath, plant);
            string json = File.ReadAllText(plantPath);
            Assert.Contains("\"cadSource\"", json);
            Assert.Contains("\"glbPath\"", json);
            PlantLayout loaded = PlantLayoutJson.Load(plantPath);
            Assert.NotNull(loaded.CadSource);
            Assert.Equal(plant.CadSource!.InputPath, loaded.CadSource!.InputPath);
            Assert.Equal("cell.dxf", loaded.CadSource.FileName);
            Assert.Equal("dxf", loaded.CadSource.Format);
            Assert.Equal(1.0, loaded.CadSource.Deflection);
            Assert.Equal(CadSynthetic.SampleSha, loaded.CadSource.Sha256);
            Assert.Equal(CadSynthetic.SampleGlbPath, loaded.CadSource.GlbPath);
            Assert.Equal(CadSynthetic.SampleMetadataPath, loaded.CadSource.MetadataPath);
            Assert.Equal(120, loaded.CadSource.TriangleCount);
            Assert.Equal(4, loaded.CadSource.NodeCount);
            Assert.Equal(2, loaded.CadSource.LayerCount);
            Assert.Equal(3, loaded.CadSource.PlaceholderCount);
            Assert.Equal(loaded.CadSource.ImportedAtUtc, plant.CadSource.ImportedAtUtc);

            // A plant without CAD provenance keeps the property null and omits it from JSON.
            PlantLayout plain = PlantLayout.Create("Plain", "plain");
            string plainJson = PlantLayoutJson.Serialize(plain);
            Assert.DoesNotContain("cadSource", plainJson);
            Assert.Null(PlantLayoutJson.Deserialize(plainJson).CadSource);

            // .vpproj embeds the same plant section (PascalCase) including CadSource.
            string projectPath = Path.Combine(dir, "project.vpproj");
            ProjectService.Save(projectPath, Array.Empty<SceneObjectViewModel>(), plantLayout: plant);
            string projectJson = File.ReadAllText(projectPath);
            Assert.Contains("\"CadSource\"", projectJson);
            PlantLayout? fromProject = ProjectService.LoadPlantLayout(projectPath);
            Assert.NotNull(fromProject);
            Assert.NotNull(fromProject!.CadSource);
            Assert.Equal(plant.CadSource.Sha256, fromProject.CadSource!.Sha256);
            Assert.Equal(plant.CadSource.PlaceholderCount, fromProject.CadSource.PlaceholderCount);
            Assert.Equal("Cell A", fromProject.Zones.Single().Name);

            // Clone keeps a deep copy of the provenance record.
            PlantLayout clone = plant.Clone();
            Assert.NotSame(plant.CadSource, clone.CadSource);
            clone.CadSource!.FileName = "changed.dxf";
            Assert.Equal("cell.dxf", plant.CadSource.FileName);
        }
        finally { Cleanup(dir); }
    }
}
