using System;
using System.IO;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>
/// View-model level tests for the M1a plant explorer, equipment library browser and station inspector.
/// They exercise <see cref="PlantEditorViewModel"/> directly (no Avalonia UI), using a private
/// <see cref="UndoRedoManager"/> instance so the global undo stack is never touched.
/// </summary>
public class PlantEditorTests
{
    private static PlantEditorViewModel NewEditor(out UndoRedoManager undo, PlantLayout? plant = null)
    {
        undo = new UndoRedoManager { RecordingEnabled = true };
        return new PlantEditorViewModel(EquipmentLibrary.LoadDefault(), undo, plant);
    }

    private static PlantStation AddFirstStation(PlantEditorViewModel editor, string modelId = "eq.cnc.vmc850@1.2.0")
    {
        editor.AddZone();
        editor.AddLine();
        var station = editor.AddStation(modelId);
        Assert.NotNull(station);
        return station!;
    }

    // ---------- plant explorer ----------

    [Fact]
    public void NewEditor_HasNoPlant_AndAddZoneCreatesPlantTree()
    {
        var editor = NewEditor(out var undo);
        Assert.Null(editor.Plant);
        Assert.True(editor.HasNoPlant);
        Assert.False(editor.HasPlant);
        Assert.Empty(editor.TreeRoots);
        Assert.Null(editor.SelectedNode);
        Assert.Null(editor.SelectedStation);
        Assert.Null(editor.StationInspector);
        Assert.False(editor.CanAddLine);
        Assert.False(editor.CanAddStation);
        Assert.False(editor.CanAddEquipment);
        Assert.False(undo.CanUndo);

        editor.AddZone();

        Assert.NotNull(editor.Plant);
        Assert.True(editor.HasPlant);
        Assert.Equal(PlantLayout.DefaultId, editor.Plant!.Id);
        var zone = Assert.Single(editor.Plant.Zones);
        Assert.Equal("zone_1", zone.Id);
        Assert.False(string.IsNullOrWhiteSpace(zone.Name));

        var root = Assert.Single(editor.TreeRoots);
        Assert.Equal(PlantTreeNodeKind.Plant, root.Kind);
        Assert.Equal(PlantLayout.DefaultId, root.Id);
        Assert.Equal(editor.Plant.Name, root.Name);
        Assert.Equal(root.Id, root.Detail);
        Assert.Equal("plant_1", root.Tooltip);

        var zoneNode = Assert.Single(root.Children);
        Assert.Equal(PlantTreeNodeKind.Zone, zoneNode.Kind);
        Assert.Equal("zone_1", zoneNode.Id);
        Assert.Equal(zone.Name, zoneNode.Name);
        Assert.Equal("zone_1", zoneNode.Detail);
        Assert.Same(root, zoneNode.Parent);
        Assert.True(zoneNode.IsZone);
        Assert.False(zoneNode.IsPlant);
        Assert.Same(zoneNode, editor.SelectedNode);
        Assert.Same(zone, editor.TargetZone);
        Assert.Null(editor.TargetLine);
        Assert.True(editor.CanAddLine);
        Assert.True(editor.CanRenameSelected);
        Assert.True(editor.CanDeleteSelected);
        Assert.True(undo.CanUndo);
        Assert.True(editor.HasStatusText);
    }

    [Fact]
    public void TreeActions_BuildHierarchy_AndUseAncestorSelectionContext()
    {
        var editor = NewEditor(out _);
        editor.AddZone();
        editor.AddLine();
        Assert.Equal("line_1", editor.SelectedNode!.Id);
        Assert.Equal(PlantTreeNodeKind.Line, editor.SelectedNode.Kind);

        var station = editor.AddStation(null);
        Assert.NotNull(station);
        Assert.Equal("st_10", station!.Id);
        Assert.Equal(PlantTreeNodeKind.Station, editor.SelectedNode!.Kind);
        Assert.Same(station, editor.SelectedStation);
        Assert.True(editor.HasSelectedStation);
        Assert.NotNull(editor.StationInspector);
        Assert.Same(station, editor.StationInspector!.Station);
        Assert.True(editor.CanAddEquipment);
        Assert.Equal("st_10\n" + station.ModelId, editor.SelectedNode.Tooltip);

        var equipment = editor.AddEquipment("eq.sensor.post@1.0.0");
        Assert.NotNull(equipment);
        Assert.Equal("eqp_1", equipment!.Id);
        Assert.Equal("eq.sensor.post@1.0.0", equipment.ModelId);
        Assert.Same(equipment, Assert.Single(station.Equipment));
        Assert.Equal(PlantTreeNodeKind.Equipment, editor.SelectedNode!.Kind);
        Assert.Null(editor.SelectedStation);
        Assert.Null(editor.StationInspector);

        // Equipment selection still points at the ancestor station / line / zone for add actions.
        Assert.Same(station, editor.TargetStation);
        Assert.NotNull(editor.TargetLine);
        Assert.NotNull(editor.TargetZone);
        Assert.True(editor.CanAddStation);
        Assert.True(editor.CanAddEquipment);

        // Adding a station while an equipment node is selected appends to the same line.
        var second = editor.AddStation("eq.cnc.lathe@2.1.0");
        Assert.NotNull(second);
        Assert.Equal("st_20", second!.Id);
        Assert.Equal(new[] { "st_10", "st_20" }, editor.Plant!.EnumerateStations().Select(s => s.Id).ToArray());
        Assert.Equal(2, editor.PlantRoot!.Children.Single().Children.Single().Children.Count);
    }

    [Fact]
    public void AddActions_RequireMatchingSelection_AndReportStatus()
    {
        var editor = NewEditor(out var undo);
        editor.AddZone();                       // zone_1
        editor.AddLine();                       // line_1 in zone_1
        editor.AddZone();                       // zone_2 selected (no lines yet)
        Assert.Equal("zone_2", editor.SelectedNode!.Id);

        Assert.False(editor.CanAddStation);
        Assert.False(editor.CanAddEquipment);
        Assert.Null(editor.AddStation(null));
        Assert.Null(editor.AddEquipment(null));
        Assert.True(editor.HasStatusText);
        Assert.Equal(2, editor.Plant!.Zones.Count);
        Assert.Empty(editor.Plant.EnumerateStations());

        // Root selected: no zone context for a new line.
        editor.SelectedNode = editor.PlantRoot;
        Assert.False(editor.CanAddLine);
        int zonesBefore = editor.Plant.Zones.Count;
        editor.AddLine();
        Assert.Equal(zonesBefore, editor.Plant.Zones.Count);
        Assert.True(editor.HasStatusText);

        // The line created earlier can be found through the zone; selecting it enables stations.
        editor.SelectedNode = editor.FindNode("line_1");
        Assert.True(editor.CanAddStation);
        var station = editor.AddStation(null);
        Assert.NotNull(station);
        // The new station landed in line_1 of zone_1 even though zone_2 exists.
        Assert.Equal("zone_1", editor.Plant.LocateStation(station!.Id)!.Zone.Id);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public void AddWithoutAnyLibraryModel_ReportsStatus()
    {
        var undo = new UndoRedoManager { RecordingEnabled = true };
        var editor = new PlantEditorViewModel(new EquipmentLibrary(), undo);
        Assert.Empty(editor.LibraryModels);
        Assert.False(editor.CanAddStationFromLibrary);
        editor.AddZone();
        editor.AddLine();
        Assert.Null(editor.AddStation(null));
        Assert.True(editor.HasStatusText);
        Assert.Empty(editor.Plant!.EnumerateStations());
    }

    [Fact]
    public void RenameAndDelete_UpdateModelAndTree_AndUndoRedoRestoresSnapshots()
    {
        var editor = NewEditor(out var undo);
        editor.AddZone();
        editor.AddLine();
        var station = editor.AddStation("eq.cnc.vmc850@1.2.0")!;
        var stationNode = editor.SelectedNode!;

        Assert.True(editor.RenameSelected("  CNC #1  "));
        Assert.Equal("CNC #1", station.Name);
        Assert.Equal("CNC #1", stationNode.Name);
        Assert.True(editor.HasStatusText);

        Assert.False(editor.RenameSelected("   "));
        Assert.Equal("CNC #1", station.Name);
        Assert.False(editor.RenameNode(null, "x"));

        var root = editor.PlantRoot!;
        Assert.True(editor.RenameNode(root, "Machining Hall"));
        Assert.Equal("Machining Hall", editor.Plant!.Name);
        Assert.Equal("Machining Hall", editor.PlantName);
        Assert.Equal("Machining Hall", root.Name);

        // Delete the selected station → parent line is selected afterwards.
        editor.SelectedNode = editor.FindNode(station.Id);
        Assert.True(editor.CanDeleteSelected);
        Assert.True(editor.DeleteNode(editor.SelectedNode));
        Assert.Null(editor.Plant.FindStation(station.Id));
        Assert.Empty(editor.Plant.EnumerateStations());
        Assert.Equal("line_1", editor.SelectedNode!.Id);
        Assert.Null(editor.SelectedStation);

        // The plant root itself cannot be deleted.
        editor.SelectedNode = editor.PlantRoot;
        Assert.False(editor.CanDeleteSelected);
        Assert.False(editor.DeleteNode(editor.PlantRoot));
        Assert.NotNull(editor.Plant);
        Assert.True(editor.HasStatusText);

        // Undo delete → station is restored and re-selected.
        undo.Undo();
        Assert.Equal(station.Id, editor.SelectedStation?.Id);
        Assert.Equal("CNC #1", editor.SelectedStation!.Name);
        Assert.Same(editor.SelectedStation, editor.StationInspector!.Station);

        // Undo rename (station), undo rename (plant root).
        undo.Undo();
        undo.Undo();
        Assert.Equal("CNC Vertical Machining Center VMC850", editor.SelectedStation!.Name);
        Assert.Equal("Plant", editor.Plant!.Name);
        Assert.Equal("Plant", editor.FindNode(editor.Plant.Id)!.Name);

        // Redo brings the station rename back.
        undo.Redo();
        Assert.Equal("CNC #1", editor.FindNode(station.Id)!.Station!.Name);
    }

    [Fact]
    public void DeleteCascades_EquipmentLineAndZone()
    {
        var editor = NewEditor(out _);
        var station = AddFirstStation(editor);
        var equipment = editor.AddEquipment("eq.sensor.post@1.0.0")!;
        Assert.Single(editor.Plant!.EnumerateEquipment());

        Assert.True(editor.DeleteNode(editor.FindNode(equipment.Id)));
        Assert.Empty(editor.Plant.EnumerateEquipment());
        Assert.Equal(station.Id, editor.SelectedNode!.Id);

        // Deleting the line cascades to its station and selects the zone.
        Assert.True(editor.DeleteNode(editor.FindNode("line_1")));
        Assert.Empty(editor.Plant.EnumerateLines());
        Assert.Empty(editor.Plant.EnumerateStations());
        Assert.Equal("zone_1", editor.SelectedNode!.Id);

        // Re-add inside the zone, then delete the zone itself.
        editor.AddLine();
        Assert.True(editor.DeleteNode(editor.FindNode("zone_1")));
        Assert.Empty(editor.Plant.Zones);
        Assert.Same(editor.PlantRoot, editor.SelectedNode);
    }

    [Fact]
    public void UndoFirstAddZone_RestoresNoPlant_AndRedoRestoresTree()
    {
        var editor = NewEditor(out var undo);
        editor.AddZone();
        editor.AddLine();
        editor.AddStation(null);
        Assert.NotNull(editor.Plant);

        undo.Undo(); // station
        undo.Undo(); // line
        undo.Undo(); // zone → no plant
        Assert.Null(editor.Plant);
        Assert.True(editor.HasNoPlant);
        Assert.Empty(editor.TreeRoots);
        Assert.Null(editor.SelectedNode);
        Assert.Null(editor.SelectedStation);

        undo.Redo();
        Assert.NotNull(editor.Plant);
        Assert.Equal("zone_1", Assert.Single(editor.Plant!.Zones).Id);
        Assert.Same(editor.FindNode("zone_1"), editor.SelectedNode);
        Assert.Empty(editor.Plant.EnumerateLines());
    }

    [Fact]
    public void TreeExpansionState_IsPreservedAcrossEdits_AndResetByLoadPlant()
    {
        var editor = NewEditor(out _);
        editor.AddZone();                       // zone_1
        editor.AddZone();                       // zone_2
        editor.AddLine();                       // line_1 in zone_2 (selected)
        editor.FindNode("zone_2")!.IsExpanded = false;

        editor.SelectedNode = editor.FindNode("zone_1");
        editor.AddLine();                       // rebuild keeps unrelated zone_2 collapsed

        Assert.False(editor.FindNode("zone_2")!.IsExpanded);
        Assert.True(editor.FindNode("zone_1")!.IsExpanded);
        Assert.True(editor.FindNode("line_2")!.IsExpanded);
        Assert.Equal("line_2", editor.SelectedNode!.Id);

        editor.LoadPlant(editor.Plant);
        Assert.True(editor.FindNode("zone_2")!.IsExpanded);
        Assert.True(editor.FindNode("zone_1")!.IsExpanded);
    }

    // ---------- equipment library browser ----------

    [Fact]
    public void Library_LoadsStarterManifest_WithCategoryAndTagOptions()
    {
        var editor = NewEditor(out _);
        Assert.Equal(11, editor.Library.Models.Count);
        Assert.Equal(11, editor.LibraryModels.Count);
        Assert.Equal(editor.AllCategoriesLabel, editor.LibraryCategoryOptions[0]);
        Assert.Contains("machining", editor.LibraryCategoryOptions);
        Assert.Contains("conveyor", editor.LibraryCategoryOptions);
        Assert.Equal(editor.AllTagsLabel, editor.LibraryTagOptions[0]);
        Assert.Contains("milling", editor.LibraryTagOptions);
        Assert.Contains("cnc", editor.LibraryTagOptions);
        Assert.Equal(editor.AllCategoriesLabel, editor.SelectedLibraryCategory);
        Assert.Equal(editor.AllTagsLabel, editor.SelectedLibraryTag);
        Assert.NotNull(editor.SelectedLibraryModel);
        Assert.True(editor.HasLibraryModels);
        Assert.False(editor.HasNoLibraryResults);
        Assert.False(editor.HasLibraryFilter);
        Assert.Contains("11", editor.LibraryCountText);
    }

    [Fact]
    public void Library_FiltersByTextCategoryAndTag_AndClearsFilters()
    {
        var editor = NewEditor(out _);

        editor.LibrarySearchText = "vmc";
        Assert.Equal("eq.cnc.vmc850@1.2.0", Assert.Single(editor.LibraryModels).Id);
        Assert.Equal("eq.cnc.vmc850@1.2.0", editor.SelectedLibraryModel!.Id);
        Assert.True(editor.HasLibraryFilter);

        // Tags are searchable as free text too.
        editor.LibrarySearchText = "quality-gate";
        Assert.Equal("eq.vision.station@1.0.0", Assert.Single(editor.LibraryModels).Id);

        editor.LibrarySearchText = "";
        Assert.Equal(11, editor.LibraryModels.Count);

        editor.SelectedLibraryCategory = "conveyor";
        Assert.Equal(new[] { "eq.conveyor.belt@1.0.0", "eq.conveyor.roller@1.0.0" }, editor.LibraryModels.Select(m => m.Id).ToArray());

        editor.SelectedLibraryTag = "roller";
        Assert.Equal("eq.conveyor.roller@1.0.0", Assert.Single(editor.LibraryModels).Id);

        // Category filter cleared via the "all" label, tag filter still applies.
        editor.SelectedLibraryCategory = editor.AllCategoriesLabel;
        Assert.Equal("eq.conveyor.roller@1.0.0", Assert.Single(editor.LibraryModels).Id);

        editor.SelectedLibraryTag = editor.AllTagsLabel;
        Assert.Equal(11, editor.LibraryModels.Count);
        Assert.False(editor.HasLibraryFilter);

        // Empty result clears the selection and exposes the empty state.
        editor.LibrarySearchText = "no-such-model-xyz";
        Assert.Empty(editor.LibraryModels);
        Assert.True(editor.HasNoLibraryResults);
        Assert.False(editor.HasLibraryModels);
        Assert.Null(editor.SelectedLibraryModel);
        Assert.True(editor.HasLibraryFilter);

        editor.ClearLibraryFiltersCommand.Execute(null);
        Assert.Equal(11, editor.LibraryModels.Count);
        Assert.Equal("", editor.LibrarySearchText);
        Assert.Equal(editor.AllCategoriesLabel, editor.SelectedLibraryCategory);
        Assert.Equal(editor.AllTagsLabel, editor.SelectedLibraryTag);
        Assert.False(editor.HasLibraryFilter);
        Assert.NotNull(editor.SelectedLibraryModel);
    }

    [Fact]
    public void Library_MarksPlaceholderSources_AndFormatsFootprint()
    {
        var editor = NewEditor(out _);
        var vmc = editor.LibraryModels.Single(m => m.Id == "eq.cnc.vmc850@1.2.0");
        Assert.False(vmc.IsPlaceholder);
        Assert.True(vmc.IsResolved);
        Assert.Contains("machining", vmc.Subtitle);
        Assert.Contains("2400", vmc.Subtitle);
        Assert.Contains("1000", vmc.Subtitle);
        Assert.Equal("builtin:equip/cnc-vmc850", vmc.Model.Source);

        var belt = editor.LibraryModels.Single(m => m.Id == "eq.conveyor.belt@1.0.0");
        Assert.False(belt.IsPlaceholder);
        Assert.True(belt.IsResolved);
        Assert.Contains("conveyor", belt.Subtitle);
        Assert.Contains("3000", belt.Subtitle);

        // All 11 starter models are now resolved real geometry → no placeholder badges in the library browser.
        Assert.DoesNotContain(editor.LibraryModels, m => m.IsPlaceholder);

        // Placeholder detection covers registered placeholders and any builtin:placeholder/... source — kept as fallback for old manifests.
        Assert.True(LibraryModelItem.IsPlaceholderSource("builtin:placeholder/sorter-delta"));
        Assert.True(LibraryModelItem.IsPlaceholderSource("builtin:placeholder/custom-unregistered"));
        Assert.False(LibraryModelItem.IsPlaceholderSource("builtin:part/roller"));
        Assert.False(LibraryModelItem.IsPlaceholderSource("builtin:scene/palletizing"));
        Assert.False(LibraryModelItem.IsPlaceholderSource("builtin:equip/cnc-lathe"));
        Assert.False(LibraryModelItem.IsPlaceholderSource("custom/machine.glb"));
        Assert.False(LibraryModelItem.IsPlaceholderSource(null));

        // A legacy manifest model pointing at a placeholder source still shows the Placeholder badge.
        var legacy = new LibraryModelItem(EquipmentModelDefinition.Create("eq.legacy.lathe", "1.0.0", "Legacy lathe", "machining",
            "builtin:placeholder/cnc-lathe", 2600, 2000, 1800));
        Assert.True(legacy.IsPlaceholder);
        Assert.False(legacy.IsResolved);
        Assert.False(string.IsNullOrWhiteSpace(legacy.BadgeText));
    }

    [Fact]
    public void AddSelectedModelAsStation_CopiesModelDefaults_AndPlacesBesidePreviousStation()
    {
        var editor = NewEditor(out _);
        editor.AddZone();
        editor.AddLine();
        var vmcItem = editor.LibraryModels.Single(m => m.Id == "eq.cnc.vmc850@1.2.0");
        editor.SelectedLibraryModel = vmcItem;
        Assert.True(editor.CanAddStationFromLibrary);

        editor.AddSelectedModelAsStationCommand.Execute(null);

        var first = editor.SelectedStation;
        Assert.NotNull(first);
        Assert.Equal("eq.cnc.vmc850@1.2.0", first!.ModelId);
        Assert.Equal("CNC Vertical Machining Center VMC850", first.Name);
        Assert.Equal(2400f, first.Footprint.Width);
        Assert.Equal(2200f, first.Footprint.Depth);
        Assert.Equal(1000f, first.Footprint.Clearance);
        Assert.Equal(0f, first.Transform.X);
        Assert.Equal(0f, first.Transform.Y);
        Assert.Equal(0f, first.Transform.Z);
        Assert.Equal(1f, first.Transform.Scale);
        Assert.NotNull(editor.StationInspector);
        Assert.Equal(first.Id, editor.StationInspector!.StationId);

        // Second station: unique name, placed after the first footprint plus both clearances.
        editor.AddSelectedModelAsStationCommand.Execute(null);
        var second = editor.SelectedStation!;
        Assert.Equal("st_20", second.Id);
        Assert.Equal("CNC Vertical Machining Center VMC850 2", second.Name);
        Assert.Equal(1200f + 1000f + 1000f + 1200f, second.Transform.X);
        Assert.Equal(0f, second.Transform.Y);
        Assert.Equal(0f, second.Transform.Z);

        // A different model (3000 × 900, clearance 600) is appended after the second station.
        editor.SelectedLibraryModel = editor.LibraryModels.Single(m => m.Id == "eq.conveyor.belt@1.0.0");
        editor.AddSelectedModelAsStationCommand.Execute(null);
        var third = editor.SelectedStation!;
        Assert.Equal("st_30", third.Id);
        Assert.Equal("eq.conveyor.belt@1.0.0", third.ModelId);
        Assert.Equal(4400f + 1200f + 1000f + 600f + 1500f, third.Transform.X);
        Assert.Equal(0f, third.Transform.Y);
        Assert.Equal(0f, third.Transform.Z);
        Assert.Equal(3000f, third.Footprint.Width);
        Assert.Equal(900f, third.Footprint.Depth);
        Assert.Equal(600f, third.Footprint.Clearance);

        var line = editor.Plant!.EnumerateLines().Single();
        Assert.Equal(new[] { "st_10", "st_20", "st_30" }, line.Stations.Select(s => s.Id).ToArray());
    }

    [Fact]
    public void AddSelectedModelAsStation_RequiresTargetLine()
    {
        var editor = NewEditor(out _);
        editor.AddZone();
        Assert.False(editor.CanAddStation);
        Assert.False(editor.CanAddStationFromLibrary);
        editor.AddSelectedModelAsStationCommand.Execute(null);
        Assert.Null(editor.Plant!.EnumerateStations().FirstOrDefault());
        Assert.True(editor.HasStatusText);
    }

    [Fact]
    public void PlantStationPlacement_NextPosition_AccountsForRotationAndClearance()
    {
        var line = new PlantLine { Id = "line_1", Name = "Line 1" };
        Assert.Equal(new Vector3D<float>(0, 0, 0), PlantStationPlacement.NextPosition(line, 1000, 1000, 500));

        line.Stations.Add(new PlantStation
        {
            Id = "st_10",
            ModelId = "eq.test@1.0.0",
            Transform = StationTransform.At(2000, 0, 3000, rotY: 90),
            Footprint = StationFootprint.Create(3000, 1000, 600)
        });
        // Rotated 90°: the previous station occupies 1000 mm along X (its depth).
        var next = PlantStationPlacement.NextPosition(line, 2000, 1500, 400);
        Assert.Equal(2000f + 500f + 600f + 400f + 1000f, next.X);
        Assert.Equal(0f, next.Y);
        Assert.Equal(3000f, next.Z);

        var fallback = PlantStationPlacement.DefaultFootprint(null);
        Assert.Equal(StationFootprint.DefaultWidth, fallback.Width);
        Assert.Equal(StationFootprint.DefaultDepth, fallback.Depth);
        Assert.Equal(0f, fallback.Clearance);
    }

    // ---------- station inspector ----------

    [Fact]
    public void StationInspector_EditsLiveStation_AndMirrorsTree()
    {
        var editor = NewEditor(out _);
        var station = AddFirstStation(editor);
        var inspector = editor.StationInspector!;

        Assert.Equal("st_10", inspector.StationId);
        Assert.Equal(station.Name, inspector.Name);
        Assert.Equal("eq.cnc.vmc850@1.2.0", inspector.ModelId);
        Assert.Equal(0f, inspector.PosX);
        Assert.Equal(0f, inspector.PosY);
        Assert.Equal(0f, inspector.PosZ);
        Assert.Equal(0f, inspector.RotY);
        Assert.Equal(2400f, inspector.Width);
        Assert.Equal(2200f, inspector.Depth);
        Assert.Equal(1000f, inspector.Clearance);
        Assert.False(inspector.HasError);
        Assert.Equal("", inspector.Error);
        Assert.Equal(11, inspector.ModelIdOptions.Count);
        Assert.Contains("eq.cnc.vmc850@1.2.0", inspector.ModelIdOptions);

        inspector.Name = "  VMC #1  ";
        Assert.Equal("VMC #1", station.Name);
        Assert.Equal("VMC #1", inspector.Name);
        Assert.Equal("VMC #1", editor.FindNode("st_10")!.Name);

        inspector.PosX = 1500f;
        inspector.PosY = 250f;
        inspector.PosZ = -2500f;
        inspector.RotY = 90f;
        inspector.Width = 2600f;
        inspector.Depth = 2000f;
        inspector.Clearance = 800f;

        Assert.False(inspector.HasError);
        Assert.Equal(new Vector3D<float>(1500f, 250f, -2500f), station.Transform.Pos);
        Assert.Equal(90f, station.Transform.RotY);
        Assert.Equal(2600f, station.Footprint.Width);
        Assert.Equal(2000f, station.Footprint.Depth);
        Assert.Equal(800f, station.Footprint.Clearance);
        Assert.Equal(1500f, inspector.PosX);
        Assert.Equal(2600f, inspector.Width);

        // Switching the model id updates the station and the tree node tooltip.
        inspector.ModelId = "eq.cnc.lathe@2.1.0";
        Assert.False(inspector.HasError);
        Assert.Equal("eq.cnc.lathe@2.1.0", station.ModelId);
        Assert.Equal("eq.cnc.lathe@2.1.0", inspector.ModelId);
        Assert.Equal("st_10\neq.cnc.lathe@2.1.0", editor.FindNode("st_10")!.Tooltip);

        // A valid id that is not in the library is accepted and offered in the combo afterwards.
        inspector.ModelId = "eq.custom.machine@1.0.0";
        Assert.False(inspector.HasError);
        Assert.Equal("eq.custom.machine@1.0.0", station.ModelId);
        Assert.Contains("eq.custom.machine@1.0.0", inspector.ModelIdOptions);
    }

    [Fact]
    public void StationInspector_RejectsInvalidValues_AndRevertsFields()
    {
        var editor = NewEditor(out _);
        var station = AddFirstStation(editor);
        var inspector = editor.StationInspector!;

        inspector.Name = "   ";
        Assert.True(inspector.HasError);
        Assert.False(string.IsNullOrWhiteSpace(inspector.Error));
        Assert.Equal(station.Name, inspector.Name);
        Assert.Equal("CNC Vertical Machining Center VMC850", station.Name);

        inspector.Width = 0f;
        Assert.True(inspector.HasError);
        Assert.Equal(2400f, station.Footprint.Width);
        Assert.Equal(2400f, inspector.Width);

        inspector.Depth = -5f;
        Assert.True(inspector.HasError);
        Assert.Equal(2200f, station.Footprint.Depth);

        inspector.Clearance = -1f;
        Assert.True(inspector.HasError);
        Assert.Equal(1000f, station.Footprint.Clearance);

        inspector.PosX = float.NaN;
        Assert.True(inspector.HasError);
        Assert.Equal(0f, station.Transform.Pos.X);

        inspector.PosZ = float.PositiveInfinity;
        Assert.True(inspector.HasError);
        Assert.Equal(0f, station.Transform.Pos.Z);

        inspector.ModelId = "not a model id";
        Assert.True(inspector.HasError);
        Assert.Equal("eq.cnc.vmc850@1.2.0", station.ModelId);

        inspector.ModelId = "";
        Assert.True(inspector.HasError);
        Assert.Equal("eq.cnc.vmc850@1.2.0", station.ModelId);

        // A valid edit clears the error and is applied.
        inspector.PosX = -300f;
        Assert.False(inspector.HasError);
        Assert.Equal("", inspector.Error);
        Assert.Equal(-300f, station.Transform.Pos.X);
    }

    [Fact]
    public void StationInspector_EditsAreUndoable_AndSameFieldEditsMerge()
    {
        var editor = NewEditor(out var undo);
        AddFirstStation(editor);
        var inspector = editor.StationInspector!;

        inspector.PosX = 100f;
        inspector.PosX = 200f;   // same merge key within the merge window → one undo entry
        Assert.Equal(200f, editor.SelectedStation!.Transform.Pos.X);

        undo.Undo();
        Assert.Equal(0f, editor.SelectedStation!.Transform.Pos.X);
        Assert.NotNull(editor.StationInspector);
        Assert.Equal(0f, editor.StationInspector!.PosX);

        // Different fields are separate entries.
        editor.StationInspector!.PosZ = 700f;
        editor.StationInspector!.RotY = 45f;
        undo.Undo();
        Assert.Equal(0f, editor.SelectedStation!.Transform.RotY);
        Assert.Equal(700f, editor.SelectedStation!.Transform.Pos.Z);
        undo.Undo();
        Assert.Equal(0f, editor.SelectedStation!.Transform.Pos.Z);

        // Undo all the way: the station itself disappears, then redo restores it with a fresh inspector.
        undo.Undo(); // add station
        Assert.Null(editor.SelectedStation);
        Assert.Null(editor.StationInspector);
        undo.Redo();
        Assert.NotNull(editor.SelectedStation);
        Assert.NotNull(editor.StationInspector);
        Assert.Same(editor.SelectedStation, editor.StationInspector!.Station);
        editor.StationInspector!.RotY = 30f;
        Assert.Equal(30f, editor.SelectedStation!.Transform.RotY);
    }

    [Fact]
    public void StationInspector_StaleInstanceIsIgnoredAfterSelectionChanges()
    {
        var editor = NewEditor(out _);
        AddFirstStation(editor);
        var firstStation = editor.SelectedStation!;
        var stale = editor.StationInspector!;

        // Adding a second station selects it and creates a new inspector.
        editor.AddStation("eq.conveyor.belt@1.0.0");
        var second = editor.SelectedStation!;
        Assert.NotSame(firstStation, second);
        Assert.NotSame(stale, editor.StationInspector);

        // Writes through the old inspector (e.g. a pending LostFocus commit) must not touch either station.
        stale.Name = "Should Not Apply";
        stale.PosX = 9999f;
        stale.Width = 10f;
        Assert.Equal("CNC Vertical Machining Center VMC850", firstStation.Name);
        Assert.Equal(0f, firstStation.Transform.Pos.X);
        Assert.Equal(2400f, firstStation.Footprint.Width);
        Assert.Equal("Belt Conveyor", second.Name);

        // Re-selecting the first station yields a working inspector for it.
        editor.SelectedNode = editor.FindNode(firstStation.Id);
        Assert.NotNull(editor.StationInspector);
        editor.StationInspector!.Width = 2500f;
        Assert.Equal(2500f, firstStation.Footprint.Width);
    }

    [Fact]
    public void StaleTreeNodes_FromBeforeARebuild_AreIgnored()
    {
        var editor = NewEditor(out var undo);
        editor.AddZone();
        editor.AddLine();
        editor.AddStation("eq.cnc.vmc850@1.2.0");
        var staleLineNode = editor.FindNode("line_1")!;

        // Another edit rebuilds the tree, detaching every previous node instance.
        editor.AddZone();
        Assert.NotSame(staleLineNode, editor.FindNode("line_1"));
        Assert.True(staleLineNode.Name == "Line 1");

        // A pending LostFocus commit / delete on the detached row must not touch the live plant or stack.
        int plantChanges = 0;
        editor.PlantChanged += () => plantChanges++;
        Assert.False(editor.RenameNode(staleLineNode, "Ghost line"));
        Assert.False(editor.DeleteNode(staleLineNode));
        Assert.Equal("Line 1", editor.FindNode("line_1")!.Name);
        Assert.Equal(0, plantChanges);

        // The live node still works.
        Assert.True(editor.RenameNode(editor.FindNode("line_1"), "Line A"));
        Assert.Equal("Line A", editor.Plant!.EnumerateLines().First().Name);
        Assert.True(plantChanges > 0);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public void Events_FireForPlantChangesAndSelection()
    {
        var editor = NewEditor(out _);
        int plantChanges = 0, selectionChanges = 0;
        editor.PlantChanged += () => plantChanges++;
        editor.SelectionChanged += () => selectionChanges++;

        editor.AddZone();
        Assert.True(plantChanges >= 1);
        Assert.True(selectionChanges >= 1);

        int before = plantChanges;
        editor.SelectedNode = editor.SelectedNode;   // unchanged selection
        Assert.Equal(before, plantChanges);

        editor.DeleteNode(editor.SelectedNode);
        Assert.True(plantChanges > before);
    }

    [Fact]
    public void LoadPlant_IsNotUndoable_AndClearsTemplateAndStatus()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vp-plant-editor-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string scenarioPath = Path.Combine(AppContext.BaseDirectory, "contracts", "scenario-machining.json");
            var editor = NewEditor(out var undo);
            editor.ImportScenarioFile(scenarioPath);
            Assert.NotNull(editor.ScenarioTemplate);
            Assert.True(editor.HasStatusText);

            var replacement = PlantLayout.Create("Other plant", "plant_other");
            editor.LoadPlant(replacement);

            Assert.Equal("Other plant", editor.Plant!.Name);
            Assert.Equal("Other plant", editor.PlantName);
            Assert.Empty(editor.Plant.Zones);
            Assert.Null(editor.ScenarioTemplate);
            Assert.False(editor.HasStatusText);
            Assert.Same(editor.PlantRoot, editor.SelectedNode);
            Assert.Equal(PlantTreeNodeKind.Plant, editor.SelectedNode!.Kind);
            Assert.NotNull(editor.FindNode("plant_other"));

            // LoadPlant does not push an undo entry: undo still only walks the import command.
            undo.Undo();
            Assert.Null(editor.Plant);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
