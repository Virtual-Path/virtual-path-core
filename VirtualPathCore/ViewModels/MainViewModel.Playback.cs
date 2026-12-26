using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;

namespace VirtualPathCore.ViewModels;

/// <summary>
/// Milestone M3 wiring into the main editor: simulation playback mode (bottom dock tab, scene presenter,
/// viewport station picking, paused editing) and Scenario v1 → generated per-station scene objects.
/// </summary>
public partial class MainViewModel
{
    private PlaybackScenePresenter? _playbackPresenter;

    /// <summary>Simulation playback dock view model (data source, transport, run KPIs, selected-station panel).</summary>
    public PlaybackViewModel Playback { get; private set; } = null!;

    /// <summary>
    /// True while the bottom dock shows the simulation playback panel: keyframe editing is hidden, edits are
    /// paused and viewport clicks select stations for the KPI panel instead of scene objects.
    /// </summary>
    [ObservableProperty]
    private bool _isPlaybackMode;

    /// <summary>Keyframe timeline panel is shown only outside playback mode.</summary>
    public bool IsKeyframeDockMode => !IsPlaybackMode;

    /// <summary>Editing affordances (toolbar, inspectors, gizmo, keyframes) are enabled only outside playback mode.</summary>
    public bool IsEditingEnabled => !IsPlaybackMode;

    public bool IsEditingPaused => IsPlaybackMode;

    private void InitializePlayback()
    {
        Playback = new PlaybackViewModel(layoutProvider: BuildPlaybackLayout);
        Playback.FrameChanged += OnPlaybackFrameChanged;
        Playback.StateChanged += OnPlaybackStateChanged;
    }

    private PlaybackLayout BuildPlaybackLayout()
        => PlaybackLayout.FromPlant(Plant?.Plant, Plant?.Library, Plant?.ScenarioTemplate);

    partial void OnIsPlaybackModeChanged(bool value)
    {
        OnPropertyChanged(nameof(IsKeyframeDockMode));
        OnPropertyChanged(nameof(IsEditingEnabled));
        OnPropertyChanged(nameof(IsEditingPaused));
        NotifyEditingCommandState();
        if (value) EnterPlaybackMode();
        else ExitPlaybackMode();
    }

    [RelayCommand]
    private void TogglePlaybackMode()
    {
        if (IsPlaybackMode) IsPlaybackMode = false;
        else ShowPlaybackDock();
    }

    [RelayCommand]
    private void ShowPlaybackDock()
    {
        IsTimelineVisible = true;
        IsPlaybackMode = true;
    }

    [RelayCommand]
    private void ShowTimelineDock()
    {
        IsPlaybackMode = false;
        IsTimelineVisible = true;
    }

    private void EnterPlaybackMode()
    {
        if (IsAnimating) PauseAnimation();
        StopScriptPlayback();
        if (IsMeasureMode) CancelMeasure();
        if (!IsTimelineVisible) IsTimelineVisible = true;

        // Playback recolours generated per-station objects: convert the single plant placeholder root once.
        bool wasSuppress = _suppressDirty;
        _suppressDirty = true;
        try
        {
            ConvertPlantVisualToGeneratedStations();
            _playbackPresenter ??= new PlaybackScenePresenter(_sceneService);
            _playbackPresenter.Enter();
            _sceneService.InvalidateRenderCache();
            _sceneService.Invalidate();
        }
        finally
        {
            _suppressDirty = wasSuppress;
        }

        Playback.RefreshLayout();
        ApplyPlaybackFrame(Playback.CurrentFrame);
    }

    private void ExitPlaybackMode()
    {
        if (Playback.IsPlaying) Playback.Pause();
        bool wasSuppress = _suppressDirty;
        _suppressDirty = true;
        try
        {
            // Removing the playback marker pool fires SceneChanged; that must not mark the project as modified.
            _playbackPresenter?.RestoreAndClear();
        }
        finally
        {
            _suppressDirty = wasSuppress;
        }
        _sceneService.InvalidateRenderCache();
        _sceneService.Invalidate();
    }

    /// <summary>Replace the single PlantVisual placeholder root with generated per-station objects for the current plant.</summary>
    private void ConvertPlantVisualToGeneratedStations()
    {
        if (Plant?.Plant == null) return;
        foreach (var root in _sceneService.SceneObjects.Where(PlantSceneBuilder.IsPlantVisualObject).ToList())
            _sceneService.RemoveObject(root);
        ScenarioSceneGenerator.SyncFromPlant(_sceneService, Plant.Plant, Plant.Library);
        PruneSelectionToScene();
    }

    private void ApplyPlaybackFrame(PlaybackFrame? frame)
    {
        if (!IsPlaybackMode || frame == null) return;
        _playbackPresenter ??= new PlaybackScenePresenter(_sceneService);
        if (_playbackPresenter.BoundStationIds.Count == 0 && ScenarioSceneGenerator.HasGeneratedObjects(_sceneService))
            _playbackPresenter.Enter();
        bool wasSuppress = _suppressDirty;
        _suppressDirty = true;
        try
        {
            _playbackPresenter.ApplyFrame(frame, Playback.ShowBottlenecks, Playback.BottleneckStationIds);
        }
        finally
        {
            _suppressDirty = wasSuppress;
        }
    }

    private void OnPlaybackFrameChanged(PlaybackFrame frame) => ApplyPlaybackFrame(frame);

    private void OnPlaybackStateChanged()
    {
        if (!IsPlaybackMode) return;
        ApplyPlaybackFrame(Playback.CurrentFrame);
        // Keep the KPI panel in sync with a station selection made in the plant explorer.
        if (SelectedStation != null && !string.Equals(Playback.SelectedStationId, SelectedStation.Id, StringComparison.Ordinal))
            Playback.SelectStation(SelectedStation.Id);
    }

    private void OnPlaybackPlantSelectionChanged()
    {
        if (IsPlaybackMode)
            Playback.SelectStation(SelectedStation?.Id);
    }

    /// <summary>
    /// Viewport click handler used during playback: maps the clicked generated station (body, clearance pad or job
    /// marker) to its station id and selects it for the KPI panel. Clicking anything else clears the selection.
    /// Returns true when a station was selected.
    /// </summary>
    public bool SelectPlaybackStationFromObject(SceneObjectViewModel? vm)
    {
        if (!IsPlaybackMode) return false;
        string? stationId = PlaybackScenePresenter.GetStationId(vm) ?? PlaybackScenePresenter.GetMarkerStationId(vm);
        Playback.SelectStation(stationId);
        // Keep the plant explorer highlight in sync with viewport station picking (and clear it when the
        // click hit a non-station object). Selecting the node raises SelectionChanged, which mirrors the
        // same station id back into the KPI panel without looping.
        if (Plant != null)
        {
            var node = string.IsNullOrEmpty(stationId) ? null : Plant.FindNode(stationId);
            if (!ReferenceEquals(Plant.SelectedNode, node))
                Plant.SelectedNode = node;
        }
        return stationId != null;
    }

    // ---------- Scenario v1 → generated scene ----------

    /// <summary>
    /// Generate (or re-sync) the per-station 3D scene objects for a Scenario v1 document: maps the scenario to a
    /// <see cref="Models.Plant.PlantLayout"/> with <see cref="ScenarioV1Mapper.ToPlantLayout"/>, creates / updates /
    /// removes generated station objects in place (tagged with <see cref="ScenarioSceneGenerator.GeneratedMarker"/>
    /// and excluded from project saves) and loads the mapped plant into the plant explorer as one undoable step.
    /// User-created scene objects are left untouched.
    /// </summary>
    public ScenarioSceneSyncResult GenerateScenarioScene(ScenarioV1 scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        bool wasSuppress = _suppressDirty;
        _suppressDirty = true;
        ScenarioSceneSyncResult sync;
        try
        {
            // The generated per-station objects replace the single plant placeholder visual.
            foreach (var root in _sceneService.SceneObjects.Where(PlantSceneBuilder.IsPlantVisualObject).ToList())
                _sceneService.RemoveObject(root);
            sync = ScenarioSceneGenerator.Sync(_sceneService, scenario, Plant.Library);
            if (IsPlaybackMode) _playbackPresenter?.Detach();
        }
        finally
        {
            _suppressDirty = wasSuppress;
        }

        // Import into the plant workspace: records one undo step, sets the export template and raises
        // PlantChanged, which refreshes the generated objects in place (same station ids → no duplicates).
        Plant.ImportScenario(scenario);
        PruneSelectionToScene();
        _sceneService.InvalidateRenderCache();
        _sceneService.Invalidate();

        if (IsPlaybackMode)
        {
            _playbackPresenter ??= new PlaybackScenePresenter(_sceneService);
            _playbackPresenter.Enter();
            Playback.RefreshLayout();
            ApplyPlaybackFrame(Playback.CurrentFrame);
        }

        CameraInfo = string.Format(L["VmScenarioSceneGenerated"],
            sync.StationCount, sync.Added, sync.Updated, sync.Removed);
        return sync;
    }

    /// <summary>Open a Scenario v1 JSON file, generate the scene and report parse errors / import issues.</summary>
    [RelayCommand]
    private async Task GenerateScenarioSceneFromFile()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgGenerateScenarioScene"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtScenarioJson"]) { Patterns = new[] { "*.json" } } }
        });
        if (files.Count == 0) return;
        await GenerateScenarioSceneFromPathAsync(files[0].Path.LocalPath);
    }

    /// <summary>Load a Scenario v1 JSON file and generate / sync the scene from it. Returns null on failure.</summary>
    public async Task<ScenarioSceneSyncResult?> GenerateScenarioSceneFromPathAsync(string path)
    {
        ScenarioV1 scenario;
        try
        {
            scenario = ScenarioV1Json.Load(path);
        }
        catch (Exception ex)
        {
            await ShowErrorAsync(L["ErrGenerateScenarioScene"], ex.Message);
            return null;
        }

        var result = GenerateScenarioScene(scenario);
        if (result.Issues.Count > 0)
        {
            var lines = result.Issues.Take(12).Select(issue => $"• {issue.Code}: {issue.Message}").ToList();
            if (result.Issues.Count > 12) lines.Add("…");
            string message = string.Format(L["VmScenarioImportIssues"], result.Issues.Count) + "\n\n" + string.Join("\n", lines);
            await ShowMessageAsync(L["DlgImportScenarioIssues"], message, AppDialogKind.Warning);
        }
        return result;
    }

    /// <summary>Re-sync (or create) the generated per-station objects from the current plant layout.</summary>
    [RelayCommand]
    private void SyncStationsFromPlant()
    {
        if (Plant?.Plant == null) return;
        ScenarioSceneSyncResult result;
        bool wasSuppress = _suppressDirty;
        _suppressDirty = true;
        try
        {
            if (IsPlaybackMode) _playbackPresenter?.Detach();
            foreach (var root in _sceneService.SceneObjects.Where(PlantSceneBuilder.IsPlantVisualObject).ToList())
                _sceneService.RemoveObject(root);
            result = ScenarioSceneGenerator.SyncFromPlant(_sceneService, Plant.Plant, Plant.Library);
            PruneSelectionToScene();
            _sceneService.InvalidateRenderCache();
            _sceneService.Invalidate();
            if (IsPlaybackMode)
            {
                _playbackPresenter ??= new PlaybackScenePresenter(_sceneService);
                _playbackPresenter.Enter();
            }
        }
        finally
        {
            _suppressDirty = wasSuppress;
        }
        if (IsPlaybackMode)
        {
            Playback.RefreshLayout();
            ApplyPlaybackFrame(Playback.CurrentFrame);
        }
        CameraInfo = string.Format(L["VmScenarioSceneSynced"], result.StationCount, result.Added, result.Updated, result.Removed);
    }

    // ---------- file pickers for the playback data source ----------

    [RelayCommand]
    private async Task BrowsePlaybackRunJson()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgPlaybackRunJson"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtJson"]) { Patterns = new[] { "*.json" } } }
        });
        if (files.Count > 0) Playback.RunJsonPath = files[0].Path.LocalPath;
    }

    [RelayCommand]
    private async Task BrowsePlaybackEvents()
    {
        var topLevel = GetTopLevel();
        if (topLevel == null) return;
        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = L["DlgPlaybackEvents"],
            FileTypeFilter = new[] { new FilePickerFileType(L["FtNdjson"]) { Patterns = new[] { "*.ndjson", "*.jsonl", "*.txt" } } }
        });
        if (files.Count > 0) Playback.EventsPath = files[0].Path.LocalPath;
    }

    // ---------- scene helpers ----------

    /// <summary>Drop selected items whose root is no longer part of the scene (for example removed generated stations).</summary>
    private void PruneSelectionToScene()
    {
        if (_selectedObjects.Count == 0 && SelectedObject == null) return;
        var remaining = _selectedObjects.Where(IsInScene).ToList();
        bool primaryGone = SelectedObject != null && !IsInScene(SelectedObject);
        if (!primaryGone && remaining.Count == _selectedObjects.Count) return;
        SetSelection(remaining, updateSelectedObject: primaryGone);
    }
}
