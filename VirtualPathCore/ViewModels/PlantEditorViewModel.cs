using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.Cad;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.Services.UndoRedo.Commands;

namespace VirtualPathCore.ViewModels;

/// <summary>
/// UI-free editor state for the plant hierarchy and equipment library browser: plant explorer tree, node
/// selection, tree actions (add / rename / delete), equipment library search and filters, "add as station"
/// placement defaults, the station inspector facade and Scenario v1 import/export. Every structural change
/// records a snapshot-based undo step on the supplied <see cref="UndoRedoManager"/> (the global instance by
/// default) and raises <see cref="PlantChanged"/> so the document and 3D placeholder view can refresh.
/// </summary>
public partial class PlantEditorViewModel : ViewModelBase
{
    private readonly UndoRedoManager _undo;
    private readonly List<PlantTreeNode> _allNodes = new();
    private readonly Dictionary<string, bool> _expandedStates = new(StringComparer.Ordinal);
    private bool _updatingLibraryFilters;

    public PlantEditorViewModel(EquipmentLibrary? library = null, UndoRedoManager? undo = null, PlantLayout? plant = null)
    {
        _undo = undo ?? UndoRedoManager.Instance;
        Library = library ?? LoadDefaultLibrary();
        BuildLibraryOptions();
        RefreshLibrary();
        if (plant != null)
            LoadPlant(plant);
        else
            RebuildTree(null);
    }

    // ---------- events ----------

    /// <summary>Raised after the plant content, template or selection was changed (including undo/redo/import).</summary>
    public event Action? PlantChanged;

    /// <summary>Raised when <see cref="SelectedNode"/> / <see cref="SelectedStation"/> changed.</summary>
    public event Action? SelectionChanged;

    // ---------- document state ----------

    /// <summary>Equipment library used by the browser and by station placement.</summary>
    public EquipmentLibrary Library { get; private set; }

    /// <summary>Current plant layout (null for a new project without a plant).</summary>
    public PlantLayout? Plant { get; private set; }

    /// <summary>Scenario v1 document kept as the export template (products, orders, shifts, aisles, connections, simulation).</summary>
    public ScenarioV1? ScenarioTemplate { get; private set; }

    /// <summary>Last CAD conversion applied to this workspace (kept so the placeholder alignment step can be re-run).</summary>
    public CadImportResult? LastCadImport { get; private set; }

    /// <summary>Id of the line created by the last <see cref="ApplyCadImport"/> (null when nothing was imported).</summary>
    public string? LastCadImportLineId { get; private set; }

    /// <summary>True when a CAD import has been applied and the alignment step can be re-opened.</summary>
    public bool HasCadImport => LastCadImport != null;

    public ObservableCollection<PlantTreeNode> TreeRoots { get; } = new();
    public PlantTreeNode? PlantRoot => TreeRoots.Count > 0 ? TreeRoots[0] : null;

    [ObservableProperty]
    private PlantTreeNode? _selectedNode;

    [ObservableProperty]
    private StationInspectorViewModel? _stationInspector;

    [ObservableProperty]
    private string _statusText = "";

    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(HasStatusText));

    public string PlantName => Plant?.Name ?? "";
    public bool HasPlant => Plant != null;
    public bool HasNoPlant => Plant == null;
    public bool HasStatusText => !string.IsNullOrWhiteSpace(StatusText);
    public int StationCount => Plant?.EnumerateStations().Count() ?? 0;

    /// <summary>Selected station (null unless a station node is selected).</summary>
    public PlantStation? SelectedStation => SelectedStationNode?.Station;

    public bool HasSelectedStation => SelectedStation != null;

    private PlantTreeNode? SelectedStationNode => SelectedNode?.Kind == PlantTreeNodeKind.Station ? SelectedNode : null;

    // ---------- selection context (where add actions place new nodes) ----------

    /// <summary>Zone that receives new lines: the selected zone or the ancestor zone of the selection.</summary>
    public PlantZone? TargetZone => FindAncestor(SelectedNode, PlantTreeNodeKind.Zone)?.Zone;

    /// <summary>Line that receives new stations: the selected line or the ancestor line of the selection.</summary>
    public PlantLine? TargetLine => FindAncestor(SelectedNode, PlantTreeNodeKind.Line)?.Line;

    /// <summary>Station that receives new equipment: the selected station or the ancestor station of the selection.</summary>
    public PlantStation? TargetStation => FindAncestor(SelectedNode, PlantTreeNodeKind.Station)?.Station;

    public bool CanAddLine => Plant != null && TargetZone != null;
    public bool CanAddStation => Plant != null && TargetLine != null;
    public bool CanAddEquipment => Plant != null && TargetStation != null;
    public bool CanAddStationFromLibrary => CanAddStation && SelectedLibraryModel != null;
    public bool CanRenameSelected => SelectedNode != null;
    public bool CanDeleteSelected => SelectedNode != null && SelectedNode.Kind != PlantTreeNodeKind.Plant;

    partial void OnSelectedNodeChanged(PlantTreeNode? value)
    {
        StationInspector = value?.Station is { } station ? CreateStationInspector(station) : null;
        OnPropertyChanged(nameof(SelectedStation));
        OnPropertyChanged(nameof(HasSelectedStation));
        NotifyTargetState();
        SelectionChanged?.Invoke();
    }

    partial void OnSelectedLibraryModelChanged(LibraryModelItem? value)
    {
        OnPropertyChanged(nameof(CanAddStationFromLibrary));
    }

    private void NotifyTargetState()
    {
        OnPropertyChanged(nameof(TargetZone));
        OnPropertyChanged(nameof(TargetLine));
        OnPropertyChanged(nameof(TargetStation));
        OnPropertyChanged(nameof(CanAddLine));
        OnPropertyChanged(nameof(CanAddStation));
        OnPropertyChanged(nameof(CanAddEquipment));
        OnPropertyChanged(nameof(CanAddStationFromLibrary));
        OnPropertyChanged(nameof(CanRenameSelected));
        OnPropertyChanged(nameof(CanDeleteSelected));
    }

    private static PlantTreeNode? FindAncestor(PlantTreeNode? node, PlantTreeNodeKind kind)
    {
        for (var current = node; current != null; current = current.Parent)
        {
            if (current.Kind == kind)
                return current;
        }
        return null;
    }

    /// <summary>Find a node of the current tree by id (null when the plant has no such node).</summary>
    public PlantTreeNode? FindNode(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var node in _allNodes)
            if (node.Id == id) return node;
        return null;
    }

    public void ClearSelection() => SelectedNode = null;

    // ---------- document load / snapshot restore ----------

    /// <summary>
    /// Replace the document plant (project load / new project): no undo entry is recorded, the export template is
    /// cleared and the root node is selected. Pass null for a project without a plant layout.
    /// </summary>
    public void LoadPlant(PlantLayout? plant)
    {
        _expandedStates.Clear();
        ScenarioTemplate = null;
        LastCadImport = null;
        LastCadImportLineId = null;
        Plant = plant?.Clone();
        Plant?.Normalize();
        StatusText = "";
        OnPropertyChanged(nameof(HasCadImport));
        RebuildTree(Plant != null ? Plant.Id : null, preserveExpansion: false);
        OnPropertyChanged(nameof(PlantName));
        PlantChanged?.Invoke();
    }

    /// <summary>Apply a snapshot from <see cref="PlantChangeCommand"/> (undo / redo). Clones so snapshots stay immutable.</summary>
    public void ApplyPlantSnapshot(PlantLayout? snapshot, string? selectionId, ScenarioV1? scenarioTemplate = null)
    {
        Plant = snapshot?.Clone();
        Plant?.Normalize();
        ScenarioTemplate = scenarioTemplate?.Clone();
        _expandedStates.Clear();
        RebuildTree(selectionId, preserveExpansion: false);
        OnPropertyChanged(nameof(PlantName));
        PlantChanged?.Invoke();
    }

    // ---------- plant explorer tree actions ----------

    [RelayCommand]
    public void AddZone()
    {
        var before = Plant?.Clone();
        string? previousId = SelectedNode?.Id;

        if (Plant == null)
            Plant = PlantLayout.Create(LocalizationText.Get("PlantDefaultPlantName", "Plant"));

        string name = NextNumberedName("PlantDefaultZoneName", "Zone {0}", Plant.Zones.Count + 1, Plant.Zones.Select(z => z.Name));
        var zone = Plant.AddZone(name);
        RebuildTree(zone.Id);
        CompleteChange(before, "Add zone", previousId, zone.Id);
        StatusText = LocalizationText.Format("PlantStatusAddedZone", "Added zone: {0}", zone.Name);
    }

    [RelayCommand]
    public void AddLine()
    {
        if (Plant == null) return;
        var zone = TargetZone;
        if (zone == null)
        {
            StatusText = LocalizationText.Get("PlantStatusSelectZone", "Select a zone (or a line/station inside it) first.");
            return;
        }

        var before = Plant.Clone();
        string? previousId = SelectedNode?.Id;
        string name = NextNumberedName("PlantDefaultLineName", "Line {0}", Plant.EnumerateLines().Count() + 1, zone.Lines.Select(l => l.Name));
        var line = Plant.AddLine(zone.Id, name);
        RebuildTree(line.Id);
        CompleteChange(before, "Add line", previousId, line.Id);
        StatusText = LocalizationText.Format("PlantStatusAddedLine", "Added line: {0}", line.Name);
    }

    /// <summary>Add a station to the target line (toolbar button: uses the selected library model).</summary>
    [RelayCommand]
    private void AddStation() => AddStationCore(null);

    /// <summary>Add the selected library model as equipment on the target station.</summary>
    [RelayCommand]
    private void AddEquipment() => AddEquipmentCore(null);

    /// <summary>"Add as station" in the equipment library browser.</summary>
    [RelayCommand]
    private void AddSelectedModelAsStation() => AddStationCore(SelectedLibraryModel?.Id);

    /// <summary>
    /// Append a station using <paramref name="modelId"/> (or the selected library model, or the first library
    /// model when null) to the target line with footprint/clearance copied from the model and the next default
    /// position beside the previous station. Returns null when no line is selected or no model is available.
    /// </summary>
    public PlantStation? AddStation(string? modelId) => AddStationCore(modelId);

    private PlantStation? AddStationCore(string? modelId)
    {
        if (Plant == null) return null;
        var line = TargetLine;
        if (line == null)
        {
            StatusText = LocalizationText.Get("PlantStatusSelectLine", "Select a line (or a station inside it) first.");
            return null;
        }

        var model = ResolveLibraryModel(modelId, out string resolvedId);
        if (string.IsNullOrWhiteSpace(resolvedId))
        {
            StatusText = LocalizationText.Get("PlantStatusNoLibraryModel", "No equipment model is available to add.");
            return null;
        }

        var before = Plant.Clone();
        string? previousId = SelectedNode?.Id;
        string baseName = model != null && !string.IsNullOrWhiteSpace(model.Name)
            ? model.Name
            : NextNumberedName("PlantDefaultStationName", "Station {0}", Plant.EnumerateStations().Count() + 1, line.Stations.Select(s => s.Name));
        string name = UniqueName(line.Stations.Select(s => s.Name), baseName);

        var footprint = PlantStationPlacement.DefaultFootprint(model);
        var position = PlantStationPlacement.NextPosition(line, footprint.Width, footprint.Depth, footprint.Clearance);
        var station = Plant.AddStation(line.Id, resolvedId, name);
        station.Transform = StationTransform.At(position.X, position.Y, position.Z);
        station.Footprint = footprint;

        RebuildTree(station.Id);
        CompleteChange(before, "Add station", previousId, station.Id);
        StatusText = LocalizationText.Format("PlantStatusAddedStation", "Added station: {0}", station.Name);
        return station;
    }

    /// <summary>Add child equipment using <paramref name="modelId"/> (or the selected / first library model) to the target station.</summary>
    public PlantEquipment? AddEquipment(string? modelId) => AddEquipmentCore(modelId);

    private PlantEquipment? AddEquipmentCore(string? modelId)
    {
        if (Plant == null) return null;
        var station = TargetStation;
        if (station == null)
        {
            StatusText = LocalizationText.Get("PlantStatusSelectStation", "Select a station (or equipment on it) first.");
            return null;
        }

        var model = ResolveLibraryModel(modelId, out string resolvedId);
        if (string.IsNullOrWhiteSpace(resolvedId))
        {
            StatusText = LocalizationText.Get("PlantStatusNoLibraryModel", "No equipment model is available to add.");
            return null;
        }

        var before = Plant.Clone();
        string? previousId = SelectedNode?.Id;
        string baseName = model != null && !string.IsNullOrWhiteSpace(model.Name)
            ? model.Name
            : NextNumberedName("PlantDefaultEquipmentName", "Equipment {0}", Plant.EnumerateEquipment().Count() + 1, station.Equipment.Select(e => e.Name));
        string name = UniqueName(station.Equipment.Select(e => e.Name), baseName);
        var equipment = Plant.AddEquipment(station.Id, resolvedId, name);

        RebuildTree(equipment.Id);
        CompleteChange(before, "Add equipment", previousId, equipment.Id);
        StatusText = LocalizationText.Format("PlantStatusAddedEquipment", "Added equipment: {0}", equipment.Name);
        return equipment;
    }

    /// <summary>Rename any tree node (plant, zone, line, station or equipment). Empty names are rejected.</summary>
    public bool RenameNode(PlantTreeNode? node, string? newName)
    {
        // Nodes are rebuilt on every structural change; edits coming from a stale (detached) row are ignored.
        if (Plant == null || node == null || !_allNodes.Contains(node)) return false;
        string name = (newName ?? "").Trim();
        if (name.Length == 0)
        {
            StatusText = LocalizationText.Get("PlantErrNameEmpty", "Name must not be empty.");
            return false;
        }
        if (string.Equals(node.Name, name, StringComparison.Ordinal))
            return true;

        var before = Plant.Clone();
        bool applied = true;
        switch (node.Model)
        {
            case PlantLayout layout:
                if (string.IsNullOrEmpty(name)) { applied = false; break; }
                layout.Name = name;
                break;
            case PlantZone zone:
                zone.Name = name;
                break;
            case PlantLine line:
                line.Name = name;
                break;
            case PlantStation station:
                station.Name = name;
                break;
            case PlantEquipment equipment:
                equipment.Name = name;
                break;
            default:
                applied = false;
                break;
        }
        if (!applied) return false;

        node.Name = name;
        if (node.Kind == PlantTreeNodeKind.Plant)
            OnPropertyChanged(nameof(PlantName));
        CompleteChange(before, "Rename " + node.Kind.ToString().ToLowerInvariant(), node.Id, node.Id);
        StatusText = LocalizationText.Format("PlantStatusRenamed", "Renamed to: {0}", name);
        return true;
    }

    /// <summary>Rename the selected node.</summary>
    public bool RenameSelected(string? newName) => RenameNode(SelectedNode, newName);

    /// <summary>Delete a zone / line / station / equipment node (cascades to descendants) and select its parent.</summary>
    public bool DeleteNode(PlantTreeNode? node)
    {
        if (Plant == null || node == null || !_allNodes.Contains(node)) return false;
        if (node.Kind == PlantTreeNodeKind.Plant)
        {
            StatusText = LocalizationText.Get("PlantStatusRootNotDeletable", "The plant root cannot be deleted.");
            return false;
        }

        var before = Plant.Clone();
        string? parentId = node.Parent?.Id;
        bool removed = node.Kind switch
        {
            PlantTreeNodeKind.Zone => Plant.RemoveZone(node.Id),
            PlantTreeNodeKind.Line => Plant.RemoveLine(node.Id),
            PlantTreeNodeKind.Station => Plant.RemoveStation(node.Id),
            PlantTreeNodeKind.Equipment => Plant.RemoveEquipment(node.Id),
            _ => false
        };
        if (!removed) return false;

        string removedName = node.Name;
        RebuildTree(parentId);
        CompleteChange(before, "Delete " + node.Kind.ToString().ToLowerInvariant(), node.Id, parentId);
        StatusText = LocalizationText.Format("PlantStatusDeleted", "Deleted: {0}", removedName);
        return true;
    }

    [RelayCommand]
    private void DeleteSelectedNode() => DeleteNode(SelectedNode);

    // ---------- equipment library browser ----------

    [ObservableProperty]
    private string _librarySearchText = "";

    [ObservableProperty]
    private string _selectedLibraryCategory = "";

    [ObservableProperty]
    private string _selectedLibraryTag = "";

    [ObservableProperty]
    private LibraryModelItem? _selectedLibraryModel;

    /// <summary>Models matching the current text / category / tag filter.</summary>
    public ObservableCollection<LibraryModelItem> LibraryModels { get; } = new();

    /// <summary>Category filter choices: the localized "all" label followed by the library categories.</summary>
    public ObservableCollection<string> LibraryCategoryOptions { get; } = new();

    /// <summary>Tag filter choices: the localized "all" label followed by the library tags.</summary>
    public ObservableCollection<string> LibraryTagOptions { get; } = new();

    public string AllCategoriesLabel => LocalizationText.Get("PlantLibraryAllCategories", "All categories");
    public string AllTagsLabel => LocalizationText.Get("PlantLibraryAllTags", "All tags");

    public bool HasLibraryModels => LibraryModels.Count > 0;
    public bool HasNoLibraryResults => LibraryModels.Count == 0;

    public string LibraryCountText => LocalizationText.Format(
        "PlantLibraryCount", "{0} of {1} models",
        LibraryModels.Count, Library.Models.Count(m => m != null));

    public bool HasLibraryFilter => !string.IsNullOrWhiteSpace(LibrarySearchText)
                                    || !IsAllCategory(SelectedLibraryCategory)
                                    || !IsAllTag(SelectedLibraryTag);

    partial void OnLibrarySearchTextChanged(string value) => RefreshLibrary();

    partial void OnSelectedLibraryCategoryChanged(string value) => RefreshLibrary();

    partial void OnSelectedLibraryTagChanged(string value) => RefreshLibrary();

    [RelayCommand]
    private void ClearLibraryFilters()
    {
        _updatingLibraryFilters = true;
        try
        {
            LibrarySearchText = "";
            SelectedLibraryCategory = AllCategoriesLabel;
            SelectedLibraryTag = AllTagsLabel;
        }
        finally
        {
            _updatingLibraryFilters = false;
        }
        RefreshLibrary();
    }

    private bool IsAllCategory(string? value) => string.IsNullOrWhiteSpace(value) || value == AllCategoriesLabel;

    private bool IsAllTag(string? value) => string.IsNullOrWhiteSpace(value) || value == AllTagsLabel;

    private void BuildLibraryOptions()
    {
        _updatingLibraryFilters = true;
        try
        {
            LibraryCategoryOptions.Clear();
            LibraryCategoryOptions.Add(AllCategoriesLabel);
            var categories = (Library.Models ?? new List<EquipmentModelDefinition>())
                .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Category))
                .Select(m => m.Category)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(c => c, StringComparer.OrdinalIgnoreCase);
            foreach (var category in categories)
                LibraryCategoryOptions.Add(category);
            SelectedLibraryCategory = AllCategoriesLabel;

            LibraryTagOptions.Clear();
            LibraryTagOptions.Add(AllTagsLabel);
            var tags = (Library.Models ?? new List<EquipmentModelDefinition>())
                .Where(m => m?.Tags != null)
                .SelectMany(m => m.Tags)
                .Where(t => !string.IsNullOrWhiteSpace(t))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t, StringComparer.OrdinalIgnoreCase);
            foreach (var tag in tags)
                LibraryTagOptions.Add(tag);
            SelectedLibraryTag = AllTagsLabel;
        }
        finally
        {
            _updatingLibraryFilters = false;
        }
    }

    private void RefreshLibrary()
    {
        if (_updatingLibraryFilters) return;

        string? category = IsAllCategory(SelectedLibraryCategory) ? null : SelectedLibraryCategory;
        string? tag = IsAllTag(SelectedLibraryTag) ? null : SelectedLibraryTag;
        string? text = string.IsNullOrWhiteSpace(LibrarySearchText) ? null : LibrarySearchText.Trim();

        var results = Library.Search(category: category, tags: tag == null ? null : new[] { tag }, text: text);
        string? previousId = SelectedLibraryModel?.Id;
        LibraryModels.Clear();
        foreach (var model in results)
            LibraryModels.Add(new LibraryModelItem(model));

        var keep = previousId == null ? null : LibraryModels.FirstOrDefault(m => string.Equals(m.Id, previousId, StringComparison.Ordinal));
        SelectedLibraryModel = keep ?? LibraryModels.FirstOrDefault();

        OnPropertyChanged(nameof(HasLibraryModels));
        OnPropertyChanged(nameof(HasNoLibraryResults));
        OnPropertyChanged(nameof(LibraryCountText));
        OnPropertyChanged(nameof(HasLibraryFilter));
        OnPropertyChanged(nameof(CanAddStationFromLibrary));
    }

    // ---------- station inspector commits (called by StationInspectorViewModel) ----------

    internal void CommitStationName(StationInspectorViewModel inspector, string? value)
    {
        if (!IsCurrentInspector(inspector)) return;
        string name = (value ?? "").Trim();
        if (name.Length == 0)
        {
            inspector.SetError(LocalizationText.Get("PlantErrNameEmpty", "Name must not be empty."));
            inspector.Refresh();
            return;
        }
        inspector.ClearError();
        var station = inspector.Station;
        if (string.Equals(station.Name, name, StringComparison.Ordinal))
        {
            inspector.Refresh();
            return;
        }
        ApplyStationMutation(inspector, "Rename station", $"station:{station.Id}:name", s => s.Name = name, node => node.Name = name);
    }

    internal void CommitStationModelId(StationInspectorViewModel inspector, string? value)
    {
        if (!IsCurrentInspector(inspector)) return;
        string modelId = (value ?? "").Trim();
        if (!EquipmentModelId.IsValid(modelId))
        {
            inspector.SetError(LocalizationText.Get("PlantErrModelIdInvalid", "Enter a valid equipment model id (eq.<name>@<version>)."));
            inspector.Refresh();
            return;
        }
        inspector.ClearError();
        var station = inspector.Station;
        if (string.Equals(station.ModelId, modelId, StringComparison.Ordinal))
        {
            inspector.Refresh();
            return;
        }
        if (!inspector.ModelIdOptions.Contains(modelId))
            inspector.ModelIdOptions.Insert(0, modelId);
        ApplyStationMutation(
            inspector,
            "Change station model",
            $"station:{station.Id}:model",
            s => s.ModelId = modelId,
            node => node.Tooltip = $"{node.Id}\n{modelId}");
    }

    internal void CommitStationNumber(StationInspectorViewModel inspector, StationField field, float value)
    {
        if (!IsCurrentInspector(inspector)) return;
        string? error = null;
        if (!float.IsFinite(value))
        {
            error = LocalizationText.Get("PlantErrNumberInvalid", "Value must be a finite number.");
        }
        else
        {
            switch (field)
            {
                case StationField.Width:
                case StationField.Depth:
                    if (value <= 0f)
                        error = LocalizationText.Get("PlantErrFootprintPositive", "Footprint width and depth must be greater than 0 mm.");
                    break;
                case StationField.Clearance:
                    if (value < 0f)
                        error = LocalizationText.Get("PlantErrClearanceNonNegative", "Clearance must be 0 mm or more.");
                    break;
            }
        }
        if (error != null)
        {
            inspector.SetError(error);
            inspector.Refresh();
            return;
        }
        inspector.ClearError();

        var station = inspector.Station;
        if (MathF.Abs(GetStationField(station, field) - value) < 1e-4f)
        {
            inspector.Refresh();
            return;
        }

        string description = field switch
        {
            StationField.PosX or StationField.PosY or StationField.PosZ => "Move station",
            StationField.RotY => "Rotate station",
            StationField.Width or StationField.Depth => "Resize station footprint",
            _ => "Edit station clearance"
        };
        ApplyStationMutation(inspector, description, $"station:{station.Id}:{field}", s => SetStationField(s, field, value), null);
    }

    // ---------- station inspector: process & buffer commits ----------

    private const string CycleMergePrefix = "process.cycle";

    internal void CommitCycleTimeDist(StationInspectorViewModel inspector, string? value)
    {
        if (!IsCurrentInspector(inspector)) return;
        string dist = (value ?? "").Trim();
        if (!StationInspectorViewModel.IsKnownDistribution(dist))
        {
            inspector.SetError(LocalizationText.Get("PlantErrCycleDistInvalid", "Choose a valid cycle-time distribution."));
            inspector.Refresh();
            return;
        }
        inspector.ClearError();
        var station = inspector.Station;
        string current = station.Process?.CycleTime?.Dist ?? "";
        if (string.Equals(current, dist, StringComparison.Ordinal))
        {
            inspector.Refresh();
            return;
        }

        var replacement = CreateDistribution(dist, station.Process?.CycleTime);
        string? validation = replacement.Validate();
        if (validation != null)
        {
            inspector.SetError(CycleTimeError(validation));
            inspector.Refresh();
            return;
        }
        ApplyStationMutation(
            inspector,
            "Change cycle-time distribution",
            $"station:{station.Id}:{CycleMergePrefix}.dist",
            s =>
            {
                var process = s.Process ??= new StationProcess();
                process.CycleTime = replacement;
            },
            null);
    }

    internal void CommitCycleTimeParameter(StationInspectorViewModel inspector, StationCycleField field, float value)
    {
        if (!IsCurrentInspector(inspector)) return;
        var station = inspector.Station;
        var current = station.Process?.CycleTime;
        string dist = current?.Dist ?? ProcessTimeDistribution.ConstantDist;
        if (!StationInspectorViewModel.IsKnownDistribution(dist) || !StationInspectorViewModel.FieldAppliesTo(dist, field))
        {
            inspector.SetError(LocalizationText.Get("PlantErrCycleFieldNotApplicable", "This cycle-time parameter is not used by the selected distribution."));
            inspector.Refresh();
            return;
        }
        if (!float.IsFinite(value))
        {
            inspector.SetError(LocalizationText.Get("PlantErrNumberInvalid", "Value must be a finite number."));
            inspector.Refresh();
            return;
        }

        double number = ToStored(value);
        bool mustBePositive = field is StationCycleField.StdDev or StationCycleField.Sigma;
        bool allowNegative = field == StationCycleField.Mu;
        string? error = null;
        if (mustBePositive && number <= 0d)
            error = LocalizationText.Get("PlantErrCyclePositive", "Value must be greater than 0.");
        else if (!allowNegative && number < 0d)
            error = LocalizationText.Get("PlantErrCycleNonNegative", "Value must be 0 or more.");
        if (error != null)
        {
            inspector.SetError(error);
            inspector.Refresh();
            return;
        }

        // Only the fields belonging to the active distribution are populated; clones keep everything else intact.
        var candidate = current != null && string.Equals(current.Dist, dist, StringComparison.Ordinal)
            ? current.Clone()
            : CreateDistribution(dist, current);
        switch (field)
        {
            case StationCycleField.Value:
                candidate.Value = number;
                break;
            case StationCycleField.Min:
                candidate.Min = number;
                break;
            case StationCycleField.Max:
                candidate.Max = number;
                break;
            case StationCycleField.Mode:
                candidate.Mode = number;
                break;
            case StationCycleField.Mean:
                candidate.Mean = number;
                break;
            case StationCycleField.StdDev:
                candidate.StdDev = number;
                break;
            case StationCycleField.Mu:
                candidate.Mu = number;
                break;
            case StationCycleField.Sigma:
                candidate.Sigma = number;
                break;
        }

        string? validation = candidate.Validate();
        if (validation != null)
        {
            inspector.SetError(CycleTimeError(validation));
            inspector.Refresh();
            return;
        }

        double? existing = field switch
        {
            StationCycleField.Value => current?.Value,
            StationCycleField.Min => current?.Min,
            StationCycleField.Max => current?.Max,
            StationCycleField.Mode => current?.Mode,
            StationCycleField.Mean => current?.Mean,
            StationCycleField.StdDev => current?.StdDev,
            StationCycleField.Mu => current?.Mu,
            StationCycleField.Sigma => current?.Sigma,
            _ => null
        };
        inspector.ClearError();
        if (existing is double stored && Math.Abs(stored - number) < 1e-9)
        {
            inspector.Refresh();
            return;
        }

        ApplyStationMutation(
            inspector,
            "Edit cycle time",
            $"station:{station.Id}:{CycleMergePrefix}.{field.ToString().ToLowerInvariant()}",
            s =>
            {
                var process = s.Process ??= new StationProcess();
                process.CycleTime = candidate;
            },
            null);
    }

    internal void CommitCycleTimeSamples(StationInspectorViewModel inspector, string? value)
    {
        if (!IsCurrentInspector(inspector)) return;
        var station = inspector.Station;
        var current = station.Process?.CycleTime;
        string dist = current?.Dist ?? ProcessTimeDistribution.ConstantDist;
        if (!string.Equals(dist, ProcessTimeDistribution.EmpiricalDist, StringComparison.Ordinal))
        {
            inspector.SetError(LocalizationText.Get("PlantErrCycleFieldNotApplicable", "This cycle-time parameter is not used by the selected distribution."));
            inspector.Refresh();
            return;
        }

        string raw = (value ?? "").Trim();
        if (raw.Length >= 2 && raw[0] == '[' && raw[^1] == ']')
            raw = raw[1..^1];

        var samples = new List<double>();
        bool valid = true;
        foreach (string token in raw.Split(new[] { ',', ';', '，', '；', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string part = token.Trim();
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                || !double.IsFinite(parsed) || parsed < 0d)
            {
                valid = false;
                break;
            }
            samples.Add(Math.Round(parsed, 4));
        }
        if (!valid || samples.Count == 0)
        {
            inspector.SetError(LocalizationText.Get("PlantErrCycleSamples", "Enter one or more sample values ≥ 0, separated by commas."));
            inspector.Refresh();
            return;
        }

        var candidate = new ProcessTimeDistribution { Dist = ProcessTimeDistribution.EmpiricalDist, Samples = samples };
        string? validation = candidate.Validate();
        if (validation != null)
        {
            inspector.SetError(CycleTimeError(validation));
            inspector.Refresh();
            return;
        }

        inspector.ClearError();
        var existing = current?.Samples;
        if (existing != null && existing.Count == samples.Count && existing.Zip(samples, (a, b) => Math.Abs(a - b) < 1e-9).All(equal => equal))
        {
            inspector.Refresh();
            return;
        }

        ApplyStationMutation(
            inspector,
            "Edit cycle-time samples",
            $"station:{station.Id}:{CycleMergePrefix}.samples",
            s =>
            {
                var process = s.Process ??= new StationProcess();
                process.CycleTime = candidate;
            },
            null);
    }

    internal void CommitStationProcessValue(StationInspectorViewModel inspector, StationProcessField field, string? text)
    {
        if (!IsCurrentInspector(inspector)) return;
        var station = inspector.Station;
        string raw = (text ?? "").Trim();
        double? parsed = null;
        if (raw.Length > 0)
        {
            string normalized = raw.Replace('，', '.').Replace(',', '.');
            if (!double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out double number) || !double.IsFinite(number))
            {
                inspector.SetError(LocalizationText.Get("PlantErrNumberInvalid", "Value must be a finite number."));
                inspector.Refresh();
                return;
            }
            parsed = number;
        }

        string? error = null;
        if (parsed is double value)
        {
            switch (field)
            {
                case StationProcessField.Setup when value < 0d:
                    error = LocalizationText.Get("PlantErrSetupNonNegative", "Setup time must be 0 s or more, or empty to omit it.");
                    break;
                case StationProcessField.Mtbf when value <= 0d:
                    error = LocalizationText.Get("PlantErrMtbfPositive", "MTBF must be greater than 0 s, or empty to omit it.");
                    break;
                case StationProcessField.Mttr when value < 0d:
                    error = LocalizationText.Get("PlantErrMttrNonNegative", "MTTR must be 0 s or more, or empty to omit it.");
                    break;
            }
        }
        if (error != null)
        {
            inspector.SetError(error);
            inspector.Refresh();
            return;
        }

        inspector.ClearError();
        double? existing = field switch
        {
            StationProcessField.Setup => station.Process?.Setup,
            StationProcessField.Mtbf => station.Process?.Mtbf,
            _ => station.Process?.Mttr
        };
        bool unchanged = existing is double stored && parsed is double next
            ? Math.Abs(stored - next) < 1e-9
            : existing == null && parsed == null;
        if (unchanged || (station.Process == null && parsed == null))
        {
            inspector.Refresh();
            return;
        }

        double? storedValue = parsed;
        string description = field switch
        {
            StationProcessField.Setup => "Edit setup time",
            StationProcessField.Mtbf => "Edit MTBF",
            _ => "Edit MTTR"
        };
        ApplyStationMutation(
            inspector,
            description,
            $"station:{station.Id}:process.{field.ToString().ToLowerInvariant()}",
            s =>
            {
                var process = EnsureStationProcess(s);
                switch (field)
                {
                    case StationProcessField.Setup:
                        process.Setup = storedValue;
                        break;
                    case StationProcessField.Mtbf:
                        process.Mtbf = storedValue;
                        break;
                    case StationProcessField.Mttr:
                        process.Mttr = storedValue;
                        break;
                }
            },
            null);
    }

    internal void CommitStationScrapRate(StationInspectorViewModel inspector, float value)
    {
        if (!IsCurrentInspector(inspector)) return;
        if (!float.IsFinite(value) || value < 0f || value > 1f)
        {
            inspector.SetError(LocalizationText.Get("PlantErrScrapRateRange", "Scrap rate must be between 0 and 1."));
            inspector.Refresh();
            return;
        }
        inspector.ClearError();
        var station = inspector.Station;
        double rate = ToStored(value);
        double? existing = station.Process?.ScrapRate;
        if (existing is double stored && Math.Abs(stored - rate) < 1e-9)
        {
            inspector.Refresh();
            return;
        }
        if (station.Process == null && rate == 0d)
        {
            // The inspector shows 0 for a station without a process; committing the untouched default keeps Process null.
            inspector.Refresh();
            return;
        }
        ApplyStationMutation(
            inspector,
            "Edit scrap rate",
            $"station:{station.Id}:process.scraprate",
            s => EnsureStationProcess(s).ScrapRate = rate,
            null);
    }

    internal void CommitStationBufferCapacity(StationInspectorViewModel inspector, bool inbound, string? text)
    {
        if (!IsCurrentInspector(inspector)) return;
        var station = inspector.Station;
        string raw = (text ?? "").Trim();
        int? capacity = null;
        if (raw.Length > 0)
        {
            if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed))
            {
                inspector.SetError(LocalizationText.Get("PlantErrBufferCapacity", "Buffer capacity must be a whole number ≥ 0, or empty to omit it."));
                inspector.Refresh();
                return;
            }
            capacity = parsed;
        }

        inspector.ClearError();
        int? existing = inbound ? station.Buffer?.In?.Capacity : station.Buffer?.Out?.Capacity;
        if (existing == capacity)
        {
            inspector.Refresh();
            return;
        }

        ApplyStationMutation(
            inspector,
            inbound ? "Edit inbound buffer" : "Edit outbound buffer",
            $"station:{station.Id}:buffer.{(inbound ? "in" : "out")}",
            s =>
            {
                if (capacity is int slots)
                {
                    var buffer = s.Buffer ??= new StationBuffer();
                    if (inbound) buffer.In = new BufferCapacity { Capacity = slots };
                    else buffer.Out = new BufferCapacity { Capacity = slots };
                }
                else if (s.Buffer != null)
                {
                    if (inbound) s.Buffer.In = null;
                    else s.Buffer.Out = null;
                    if (s.Buffer.In == null && s.Buffer.Out == null) s.Buffer = null;
                }
            },
            null);
    }

    private static StationProcess EnsureStationProcess(PlantStation station)
    {
        var process = station.Process ??= new StationProcess();
        process.CycleTime ??= ProcessTimeDistribution.Constant(0);
        return process;
    }

    /// <summary>Convert the inspector's float input to the stored double, trimming float noise (0.1f → 0.1).</summary>
    private static double ToStored(float value) => Math.Round((double)value, 4);

    /// <summary>
    /// Distribution created when switching the cycle-time type: overlapping parameters carry over from
    /// <paramref name="current"/> when they are valid for the target type, otherwise safe defaults are used so the
    /// result always passes <see cref="ProcessTimeDistribution.Validate"/>.
    /// </summary>
    internal static ProcessTimeDistribution CreateDistribution(string dist, ProcessTimeDistribution? current)
    {
        static double? NonNegative(double? value) => value is double v && double.IsFinite(v) && v >= 0d ? v : null;
        static double? Positive(double? value) => value is double v && double.IsFinite(v) && v > 0d ? v : null;
        static double? Finite(double? value) => value is double v && double.IsFinite(v) ? v : null;

        double? value = NonNegative(current?.Value);
        double? min = NonNegative(current?.Min);
        double? max = NonNegative(current?.Max);
        double? mode = NonNegative(current?.Mode);
        double? mean = NonNegative(current?.Mean);
        double? stdDev = Positive(current?.StdDev);
        double? mu = Finite(current?.Mu);
        double? sigma = Positive(current?.Sigma);
        var samples = current?.Samples?.Where(s => double.IsFinite(s) && s >= 0d).ToList();

        switch (dist)
        {
            case ProcessTimeDistribution.ConstantDist:
                return ProcessTimeDistribution.Constant(value ?? 0d);

            case ProcessTimeDistribution.UniformDist:
            {
                double lo = min ?? 0d;
                double hi = max ?? (mode is double m && m > lo ? m : value is double v && v > lo ? v : lo + 1d);
                if (hi < lo) hi = lo;
                return ProcessTimeDistribution.Uniform(lo, hi);
            }

            case ProcessTimeDistribution.TriangularDist:
            {
                double lo = min ?? 0d;
                double hi = max ?? 0d;
                if (max == null)
                {
                    hi = Math.Max(lo, Math.Max(mode ?? 0d, value ?? 0d));
                    if (hi <= lo) hi = lo + 2d; // room for a non-degenerate min < mode < max default
                }
                if (hi < lo) hi = lo;
                double fallbackMid = mean is double mm && mm >= lo && mm <= hi ? mm : (lo + hi) * 0.5d;
                double mid = Math.Clamp(mode ?? fallbackMid, lo, hi);
                return ProcessTimeDistribution.Triangular(lo, mid, hi);
            }

            case ProcessTimeDistribution.NormalDist:
                return ProcessTimeDistribution.Normal(mean ?? value ?? 0d, stdDev ?? 1d);

            case ProcessTimeDistribution.LogNormalDist:
                return ProcessTimeDistribution.LogNormal(mu ?? 0d, sigma ?? 1d);

            case ProcessTimeDistribution.ExponentialDist:
            {
                double m = mean is double positiveMean && positiveMean > 0d
                    ? positiveMean
                    : value is double positiveValue && positiveValue > 0d ? positiveValue : 1d;
                return ProcessTimeDistribution.Exponential(m);
            }

            case ProcessTimeDistribution.EmpiricalDist:
            {
                if (samples != null && samples.Count > 0)
                    return ProcessTimeDistribution.Empirical(samples.ToArray());
                return ProcessTimeDistribution.Empirical(value ?? mean ?? 0d);
            }

            default:
                return ProcessTimeDistribution.Constant(value ?? 0d);
        }
    }

    /// <summary>Map the model's English validation text to the localized inspector error card.</summary>
    private static string CycleTimeError(string? error)
    {
        string message = error ?? "";
        if (message.Contains("samples", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrCycleSamples", "Enter one or more sample values ≥ 0, separated by commas.");
        if (message.Contains("min must be <= mode <= max", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrCycleTriangular", "Minimum must be ≤ mode ≤ maximum.");
        if (message.Contains("min must be <= max", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrCycleRange", "Minimum must not exceed maximum.");
        if (message.Contains("must be > 0", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrCyclePositive", "Value must be greater than 0.");
        if (message.Contains("must be >= 0", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrCycleNonNegative", "Value must be 0 or more.");
        if (message.Contains("must be a finite", StringComparison.Ordinal))
            return LocalizationText.Get("PlantErrNumberInvalid", "Value must be a finite number.");
        return LocalizationText.Get("PlantErrCycleInvalid", "Enter valid cycle-time parameters for the selected distribution.");
    }

    private bool IsCurrentInspector(StationInspectorViewModel? inspector)
        => inspector != null
           && ReferenceEquals(StationInspector, inspector)
           && SelectedStationNode?.Station is { } station
           && ReferenceEquals(station, inspector.Station);

    private void ApplyStationMutation(
        StationInspectorViewModel inspector,
        string description,
        string mergeKey,
        Action<PlantStation> mutate,
        Action<PlantTreeNode>? updateNode)
    {
        if (Plant == null) return;
        var node = SelectedStationNode;
        if (node?.Station == null || !ReferenceEquals(node.Station, inspector.Station)) return;

        string id = node.Id;
        var before = Plant.Clone();
        mutate(node.Station);
        updateNode?.Invoke(node);
        CompleteChange(before, description, id, id, mergeKey);
        inspector.Refresh();
        OnPropertyChanged(nameof(SelectedStation));
    }

    private StationInspectorViewModel CreateStationInspector(PlantStation station)
    {
        var options = (Library.Models ?? new List<EquipmentModelDefinition>())
            .Where(m => m != null && !string.IsNullOrWhiteSpace(m.Id))
            .Select(m => m.Id)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (!string.IsNullOrEmpty(station.ModelId) && !options.Contains(station.ModelId, StringComparer.Ordinal))
            options.Insert(0, station.ModelId);
        return new StationInspectorViewModel(this, station, options);
    }

    private static float GetStationField(PlantStation station, StationField field) => field switch
    {
        StationField.PosX => station.Transform.X,
        StationField.PosY => station.Transform.Y,
        StationField.PosZ => station.Transform.Z,
        StationField.RotY => station.Transform.RotY,
        StationField.Width => station.Footprint.Width,
        StationField.Depth => station.Footprint.Depth,
        _ => station.Footprint.Clearance
    };

    private static void SetStationField(PlantStation station, StationField field, float value)
    {
        switch (field)
        {
            case StationField.PosX:
                station.Transform.X = value;
                break;
            case StationField.PosY:
                station.Transform.Y = value;
                break;
            case StationField.PosZ:
                station.Transform.Z = value;
                break;
            case StationField.RotY:
                station.Transform.RotY = value;
                break;
            case StationField.Width:
                station.Footprint.Width = value;
                break;
            case StationField.Depth:
                station.Footprint.Depth = value;
                break;
            case StationField.Clearance:
                station.Footprint.Clearance = value;
                break;
        }
    }

    // ---------- Scenario v1 import / export ----------

    /// <summary>
    /// Map a parsed Scenario v1 document to the plant hierarchy (resolving model ids against the equipment
    /// library), keep the scenario as the export template and replace the current plant as one undoable step.
    /// Semantic issues are returned in the result while the plant is still built.
    /// </summary>
    public ScenarioImportResult ImportScenario(ScenarioV1 scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var result = ScenarioV1Mapper.ToPlantLayout(scenario, Library);

        var before = Plant?.Clone();
        var templateBefore = ScenarioTemplate?.Clone();
        string? previousId = SelectedNode?.Id;

        ScenarioTemplate = scenario.Clone();
        Plant = result.Plant;
        Plant.Normalize();
        _expandedStates.Clear();
        RebuildTree(Plant.Id, preserveExpansion: false);
        CompleteChange(before, "Import scenario", previousId, Plant.Id, mergeKey: null, templateBefore: templateBefore, templateAfter: ScenarioTemplate, templateChanged: true);
        OnPropertyChanged(nameof(PlantName));

        StatusText = LocalizationText.Format(
            "PlantStatusScenarioImported",
            "Imported scenario: {0} zone(s), {1} line(s), {2} station(s), {3} issue(s)",
            Plant.Zones.Count, Plant.EnumerateLines().Count(), Plant.EnumerateStations().Count(), result.Issues.Count);
        return result;
    }

    /// <summary>Load a Scenario v1 JSON file from disk and import it (throws on invalid JSON / IO errors).</summary>
    public ScenarioImportResult ImportScenarioFile(string path) => ImportScenario(ScenarioV1Json.Load(path));

    /// <summary>
    /// Build the Scenario v1 document for the current plant: zones/lines/stations are regenerated from the plant
    /// and products/orders/shifts/aisles/connections/simulation come from the imported template when there is
    /// one (otherwise a minimal scenario is synthesised). Returns null when there is no plant.
    /// </summary>
    public ScenarioV1? BuildScenarioForExport()
        => Plant == null ? null : ScenarioV1Mapper.ToScenario(Plant, ScenarioTemplate);

    /// <summary>Write the export scenario as Scenario v1 JSON. Returns false when there is no plant.</summary>
    public bool ExportScenarioToFile(string path)
    {
        var scenario = BuildScenarioForExport();
        if (scenario == null) return false;
        ScenarioV1Json.Save(path, scenario);
        return true;
    }

    // ---------- CAD import & placeholder alignment (M1b / M8) ----------

    /// <summary>
    /// Target choices for the CAD import wizard: "New zone" followed by every zone of the current plant.
    /// The selected line's (or zone's) zone is marked by the caller as the preferred default.
    /// </summary>
    public IReadOnlyList<CadImportTargetOption> BuildCadImportTargets()
        => CadImportPlanner.BuildTargetOptions(Plant, TargetZone?.Id);

    /// <summary>
    /// Apply a completed CAD conversion to the plant as one undoable step: creates the plant (when
    /// absent), the target zone (new zone or the chosen existing zone) and a new line, records the
    /// CAD provenance in <see cref="PlantLayout.CadSource"/> and selects the new line. No station is
    /// created here — placeholder alignment adds stations afterwards.
    /// </summary>
    public CadImportApplyResult ApplyCadImport(CadImportResult result, CadImportTarget? target = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(result);
        var request = new CadImportRequest
        {
            InputPath = result.InputPath,
            Format = string.IsNullOrWhiteSpace(result.Format) ? "auto" : result.Format,
            Deflection = result.Metadata.Deflection > 0 ? result.Metadata.Deflection : CadImportPlanner.DefaultDeflection,
            Target = target ?? CadImportTarget.NewZone(),
            Name = name
        };
        if (!CadImportPlanner.TryBuildPlan(request, Plant, out CadImportPlan plan, out IReadOnlyList<ValidationIssue> issues, requireExistingFile: false))
            throw new ArgumentException(string.Join(" ", issues.Select(i => i.Message)), nameof(target));

        var before = Plant?.Clone();
        string? previousId = SelectedNode?.Id;
        bool plantCreated = Plant == null;
        if (Plant == null)
            Plant = PlantLayout.Create(plan.ImportName);

        PlantZone zone;
        if (plan.TargetKind == CadImportTargetKind.ExistingZone)
            zone = Plant.FindZone(plan.TargetZoneId) ?? throw new InvalidOperationException($"Zone '{plan.TargetZoneId}' was not found.");
        else
            zone = Plant.AddZone(plan.ZoneName);

        PlantLine line = Plant.AddLine(zone.Id, plan.LineName);
        Plant.CadSource = PlantCadSource.FromResult(result);

        RebuildTree(line.Id);
        LastCadImport = result;
        LastCadImportLineId = line.Id;
        OnPropertyChanged(nameof(HasCadImport));

        CadImportSummary summary = CadImportPlanner.Summarize(result);
        StatusText = LocalizationText.Format(
            "PlantStatusCadImported",
            "Imported CAD: {0} ({1}, {2} nodes, {3} layers, {4} placeholders)",
            summary.FileName, summary.Format.ToUpperInvariant(), summary.NodeCount, summary.LayerCount, summary.PlaceholderCount);

        // Record the undo step last so PlantChanged listeners (menu / toolbar enablement) see HasCadImport == true.
        CompleteChange(before, "Import CAD file", previousId, line.Id);

        return new CadImportApplyResult
        {
            ZoneId = zone.Id,
            LineId = line.Id,
            PlantCreated = plantCreated,
            ZoneCreated = plan.TargetKind == CadImportTargetKind.NewZone
        };
    }

    /// <summary>
    /// Resolve the line that receives aligned CAD stations: an explicit existing line id, otherwise the
    /// line created by the last CAD import when it still exists, otherwise the current selection's line.
    /// </summary>
    public PlantLine? ResolveCadAlignmentLine(string? lineId = null)
    {
        if (Plant == null) return null;
        PlantLine? line = Plant.FindLine(lineId);
        if (line != null) return line;
        line = Plant.FindLine(LastCadImportLineId);
        if (line != null) return line;
        return TargetLine;
    }

    /// <summary>
    /// Create stations from resolved placeholder selections and append them to the target line as a
    /// single undoable step. Positions / rotations come from the CAD metadata, footprint / clearance
    /// from the matched equipment model. Unmatched or unknown selections are skipped and reported.
    /// </summary>
    public CadAlignmentApplyResult ApplyCadAlignment(IReadOnlyList<CadAlignmentSelection> selections, string? lineId = null, EquipmentLibrary? library = null)
    {
        if (Plant == null)
        {
            return new CadAlignmentApplyResult
            {
                Applied = false,
                FailureMessage = LocalizationText.Get("CadAlignmentNoPlant", "There is no plant layout yet. Import the CAD file first.")
            };
        }

        PlantLine? line = ResolveCadAlignmentLine(lineId);
        if (line == null)
        {
            return new CadAlignmentApplyResult
            {
                Applied = false,
                FailureMessage = LocalizationText.Get("CadAlignmentNoTargetLine", "No target line is available. Import the CAD file first or select a line.")
            };
        }

        string zoneId = Plant.Zones?.FirstOrDefault(z => z?.Lines?.Any(l => ReferenceEquals(l, line)) == true)?.Id ?? "";
        string[] existingNames = line.Stations.Where(s => s != null).Select(s => s.Name).ToArray();
        CadAlignmentBuildResult build = CadAlignmentApplier.BuildStations(selections, library ?? Library, existingNames);
        if (build.Stations.Count == 0)
        {
            string message = LocalizationText.Format("CadAlignmentStatusNone", "No CAD placeholder was aligned ({0} skipped).", build.Skipped.Count);
            StatusText = message;
            return new CadAlignmentApplyResult
            {
                Applied = false,
                LineId = line.Id,
                ZoneId = zoneId,
                Skipped = build.Skipped,
                FailureMessage = message
            };
        }

        var before = Plant.Clone();
        string? previousId = SelectedNode?.Id;
        var ids = new List<string>();
        foreach (PlantStation station in build.Stations)
        {
            PlantStation added = Plant.AddStation(line.Id, station);
            ids.Add(added.Id);
        }

        RebuildTree(ids[0]);
        CompleteChange(before, "Align CAD placeholders", previousId, ids[0]);
        StatusText = LocalizationText.Format(
            "CadAlignmentStatusApplied",
            "Aligned CAD placeholders: {0} station(s) added, {1} skipped.",
            ids.Count, build.Skipped.Count);
        return new CadAlignmentApplyResult
        {
            Applied = true,
            LineId = line.Id,
            ZoneId = zoneId,
            AddedStationIds = ids,
            Skipped = build.Skipped
        };
    }

    /// <summary>
    /// Create the alignment view model for a conversion result, pre-matched against this workspace's
    /// equipment library and wired to apply stations into the resolved target line.
    /// </summary>
    public CadAlignmentViewModel CreateCadAlignmentViewModel(CadImportResult result, string? lineId = null,
        Func<CadAlignmentViewModel, CadAlignmentApplyResult>? apply = null)
    {
        string? resolvedLineId = ResolveCadAlignmentLine(lineId)?.Id;
        return new CadAlignmentViewModel(result, Library,
            apply ?? (vm => ApplyCadAlignment(vm.GetSelections(), resolvedLineId)));
    }

    // ---------- helpers ----------

    private void CompleteChange(
        PlantLayout? before,
        string description,
        string? selectionBefore,
        string? selectionAfter,
        string? mergeKey = null,
        ScenarioV1? templateBefore = null,
        ScenarioV1? templateAfter = null,
        bool templateChanged = false)
    {
        // Normal edits keep the export template unchanged, so both snapshots carry the current template;
        // scenario import passes templateChanged: true with the explicit before/after templates (where the
        // previous template may legitimately be null).
        var beforeTemplate = templateChanged ? templateBefore : ScenarioTemplate;
        var afterTemplate = templateChanged ? templateAfter : ScenarioTemplate;
        var command = new PlantChangeCommand(
            this, description, before, Plant, selectionBefore, selectionAfter, mergeKey,
            beforeTemplate, afterTemplate);
        _undo.Record(command);
        PlantChanged?.Invoke();
    }

    private EquipmentModelDefinition? ResolveLibraryModel(string? modelId, out string resolvedId)
    {
        string? requested = string.IsNullOrWhiteSpace(modelId) ? SelectedLibraryModel?.Id : modelId;
        if (string.IsNullOrWhiteSpace(requested))
            requested = Library.Models.FirstOrDefault(m => m != null)?.Id;
        if (string.IsNullOrWhiteSpace(requested) || !EquipmentModelId.IsValid(requested))
        {
            resolvedId = "";
            return null;
        }
        resolvedId = requested!;
        return Library.Find(requested);
    }

    private static EquipmentLibrary LoadDefaultLibrary()
    {
        try
        {
            return EquipmentLibrary.LoadDefault();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[PlantEditorViewModel] Equipment library load failed: {ex.Message}");
            return new EquipmentLibrary { Name = "Empty" };
        }
    }

    private void CaptureExpansionStates()
    {
        foreach (var node in _allNodes)
            _expandedStates[node.Id] = node.IsExpanded;
    }

    private void RebuildTree(string? selectId, bool preserveExpansion = true)
    {
        if (preserveExpansion)
            CaptureExpansionStates();
        _allNodes.Clear();
        TreeRoots.Clear();

        if (Plant != null)
        {
            var root = AddNode(PlantTreeNodeKind.Plant, Plant.Id, Plant.Name, Plant, null);
            foreach (var zone in Plant.Zones)
            {
                if (zone == null) continue;
                var zoneNode = AddNode(PlantTreeNodeKind.Zone, zone.Id, zone.Name, zone, root);
                foreach (var line in zone.Lines)
                {
                    if (line == null) continue;
                    var lineNode = AddNode(PlantTreeNodeKind.Line, line.Id, line.Name, line, zoneNode);
                    foreach (var station in line.Stations)
                    {
                        if (station == null) continue;
                        var stationNode = AddNode(PlantTreeNodeKind.Station, station.Id, station.Name, station, lineNode, $"{station.Id}\n{station.ModelId}");
                        foreach (var equipment in station.Equipment)
                        {
                            if (equipment == null) continue;
                            AddNode(PlantTreeNodeKind.Equipment, equipment.Id, equipment.Name, equipment, stationNode, $"{equipment.Id}\n{equipment.ModelId}");
                        }
                    }
                }
            }
            TreeRoots.Add(root);
        }

        OnPropertyChanged(nameof(PlantRoot));
        OnPropertyChanged(nameof(HasPlant));
        OnPropertyChanged(nameof(HasNoPlant));
        OnPropertyChanged(nameof(PlantName));
        OnPropertyChanged(nameof(StationCount));

        var node = FindNode(selectId);
        if (node != null)
        {
            for (var parent = node.Parent; parent != null; parent = parent.Parent)
                parent.IsExpanded = true;
        }
        SelectedNode = node;
    }

    private PlantTreeNode AddNode(PlantTreeNodeKind kind, string id, string name, object model, PlantTreeNode? parent, string? tooltip = null)
    {
        var node = new PlantTreeNode(kind, id, name, model, parent)
        {
            Detail = id,
            Tooltip = tooltip ?? id,
            IsExpanded = !_expandedStates.TryGetValue(id, out bool expanded) || expanded
        };
        _allNodes.Add(node);
        parent?.Children.Add(node);
        return node;
    }

    private static string NextNumberedName(string key, string fallback, int start, IEnumerable<string>? existingNames)
    {
        var used = new HashSet<string>((existingNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
        start = Math.Max(1, start);
        for (int i = start; i < start + 100000; i++)
        {
            string candidate = LocalizationText.Format(key, fallback, i);
            if (!used.Contains(candidate))
                return candidate;
        }
        return LocalizationText.Format(key, fallback, start);
    }

    private static string UniqueName(IEnumerable<string>? existingNames, string candidate)
    {
        var used = new HashSet<string>((existingNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(candidate))
            return candidate;
        for (int i = 2; i < 100000; i++)
        {
            string next = candidate + " " + i.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(next))
                return next;
        }
        return candidate;
    }
}
