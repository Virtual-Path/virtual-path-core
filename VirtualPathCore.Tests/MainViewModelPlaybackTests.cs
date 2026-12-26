using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.Services.UndoRedo;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

/// <summary>Integration of playback mode, the scenario scene generator and the main editor view model.</summary>
public class MainViewModelPlaybackTests
{
    private const string IntegrationEvents =
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_20\",\"entityType\":\"machine\",\"state\":\"blocked\"}\n" +
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_30\",\"entityType\":\"machine\",\"state\":\"starved\"}\n" +
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_40\",\"entityType\":\"machine\",\"state\":\"down\"}\n" +
        "{\"t\":0,\"type\":\"job.arrive\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"productId\":\"p_SHAFT\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":2,\"type\":\"job.start\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"productId\":\"p_SHAFT\",\"stationId\":\"st_10\"}\n" +
        "{\"t\":2,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":5,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"idle\"}\n" +
        "{\"t\":6,\"type\":\"machine.state\",\"entityId\":\"st_20\",\"entityType\":\"machine\",\"state\":\"processing\"}\n";

    private static ScenarioV1 MachiningScenario()
        => ScenarioV1Json.Load(PlaybackTestData.FixturePath("scenario-machining.json"));

    [Fact]
    public void PlaybackMode_ConvertsPlantVisuals_RecoloursStations_MovesMarkers_AndExitRestoresEditing()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            var scenario = MachiningScenario();
            vm.ImportScenario(scenario);
            var cube = vm.SceneService.AddCube("UserCube");

            // Before playback: the classic single PlantVisual placeholder root and the keyframe dock.
            Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.DoesNotContain(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);
            Assert.True(vm.IsEditingEnabled);
            Assert.True(vm.IsKeyframeDockMode);
            Assert.False(vm.IsPlaybackMode);
            Assert.False(vm.IsEditingPaused);
            Assert.NotNull(vm.Playback);

            // Enter playback: dock opens on the playback tab, editing is paused and the plant visual becomes per-station objects.
            vm.ShowPlaybackDockCommand.Execute(null);
            Assert.True(vm.IsPlaybackMode);
            Assert.True(vm.IsTimelineVisible);
            Assert.False(vm.IsEditingEnabled);
            Assert.False(vm.IsKeyframeDockMode);
            Assert.True(vm.IsEditingPaused);
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.Equal(4, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
            Assert.Equal(4, vm.Plant.Plant!.EnumerateStations().Count());

            var body10 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!;
            var body20 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_20")!;
            var body30 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_30")!;
            var body40 = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_40")!;
            // All four machining-fixture models resolve to dedicated procedural meshes → resolved steel-blue body colour.
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body10.SceneObject.Material!.Albedo);

            // Load run record + events: the current frame is applied to the scene immediately.
            var run = PlaybackTestData.LoadMachiningRun();
            Assert.True(vm.Playback.LoadFromJson(SimRunRecordJson.Serialize(run), IntegrationEvents, "integration"));
            Assert.Equal(PlaybackScenePresenter.ProcessingColor, body10.SceneObject.Material!.Albedo);
            Assert.Equal(PlaybackScenePresenter.BlockedColor, body20.SceneObject.Material!.Albedo);
            Assert.Equal(PlaybackScenePresenter.StarvedColor, body30.SceneObject.Material!.Albedo);
            Assert.Equal(PlaybackScenePresenter.DownColor, body40.SceneObject.Material!.Albedo);

            // Bottleneck (seed 101 → st_20) gets the golden emissive glow; other stations use their own colour.
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, body20.SceneObject.Material.Emissive);
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissiveIntensity, body20.SceneObject.Material.EmissiveIntensity, 3);
            Assert.Equal(PlaybackScenePresenter.StateEmissiveIntensity, body10.SceneObject.Material.EmissiveIntensity, 3);
            Assert.Equal(PlaybackScenePresenter.ProcessingColor.X, body10.SceneObject.Material.Emissive.X, 3);

            // One pooled job marker for the active job, at the st_10 anchor, hidden from the scene tree.
            var marker = Assert.Single(vm.SceneObjects, PlaybackScenePresenter.IsJobMarker);
            Assert.False(marker.IsVisibleInTree);
            Assert.True(marker.SceneObject.Active);
            Assert.Equal("st_10", PlaybackScenePresenter.GetMarkerStationId(marker));
            var layout = vm.Playback.Layout;
            Assert.Equal(layout.FindStation("st_10")!.Position, marker.SceneObject.Transform.Position);

            // Seeking updates station colours.
            vm.Playback.Seek(5);
            Assert.Equal(PlaybackScenePresenter.IdleColor, body10.SceneObject.Material.Albedo);
            vm.Playback.Seek(6);
            Assert.Equal(PlaybackScenePresenter.ProcessingColor, body20.SceneObject.Material.Albedo);
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, body20.SceneObject.Material.Emissive);

            // Bottleneck toggle re-applies the frame without moving the playhead.
            vm.Playback.ShowBottlenecks = false;
            Assert.Equal(PlaybackScenePresenter.ProcessingColor.X, body20.SceneObject.Material.Emissive.X, 3);
            Assert.Equal(PlaybackScenePresenter.StateEmissiveIntensity, body20.SceneObject.Material.EmissiveIntensity, 3);
            vm.Playback.ShowBottlenecks = true;
            Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, body20.SceneObject.Material.Emissive);

            // Viewport clicks during playback select stations for the KPI panel (bodies, pads, job markers).
            Assert.True(vm.SelectPlaybackStationFromObject(body30));
            Assert.Equal("st_30", vm.Playback.SelectedStationId);
            Assert.True(vm.Playback.HasSelectedStation);
            Assert.True(vm.Playback.SelectedStationStats!.HasData);
            Assert.False(vm.Playback.SelectedStationStats.IsBottleneck);
            Assert.Equal("35.9%", vm.Playback.SelectedStationStats.StarvedText); // mean starved fraction of st_30

            Assert.True(vm.SelectPlaybackStationFromObject(marker));
            Assert.Equal("st_10", vm.Playback.SelectedStationId);
            Assert.Equal("st_20", vm.Playback.PrimaryBottleneckId);

            // Clicking a non-station object clears the selection and returns false.
            Assert.False(vm.SelectPlaybackStationFromObject(cube));
            Assert.Null(vm.Playback.SelectedStationId);
            Assert.False(vm.Playback.HasSelectedStation);

            // Selecting a station in the plant workspace mirrors into the KPI panel.
            vm.Plant.SelectedNode = vm.Plant.FindNode("st_40");
            Assert.Equal("st_40", vm.Playback.SelectedStationId);
            vm.Plant.ClearSelection();
            Assert.Null(vm.Playback.SelectedStationId);

            // Editing commands are paused while playback mode is active.
            var root10 = vm.SceneObjects.Single(o => ScenarioSceneGenerator.IsGeneratedObject(o)
                && o.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker) == "st_10");
            vm.SetSelectedObject(root10);
            vm.DeleteSelectedCommand.Execute(null);
            Assert.Contains(root10, vm.SceneObjects);
            vm.PlayAnimationCommand.Execute(null);
            Assert.False(vm.IsAnimating);
            vm.UndoCommand.Execute(null);
            Assert.NotNull(vm.Plant.Plant); // undo ignored during playback
            Assert.Equal(4, vm.SceneObjects.Count(o => ScenarioSceneGenerator.IsGeneratedObject(o)
                && o.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker) != null));

            // Saving while in playback still filters every generated object and playback marker.
            Assert.Equal(new[] { cube }, vm.SceneRootsForSave().ToArray());

            // Exit playback: markers removed, original station colours restored, editing enabled again.
            vm.ShowTimelineDockCommand.Execute(null);
            Assert.False(vm.IsPlaybackMode);
            Assert.True(vm.IsTimelineVisible);
            Assert.True(vm.IsEditingEnabled);
            Assert.True(vm.IsKeyframeDockMode);
            Assert.DoesNotContain(vm.SceneObjects, PlaybackScenePresenter.IsJobMarker);
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body10.SceneObject.Material.Albedo);
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body20.SceneObject.Material.Albedo);
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body30.SceneObject.Material.Albedo);
            Assert.Equal(PlantSceneBuilder.ResolvedColor, body40.SceneObject.Material.Albedo);
            Assert.Equal(Vector3D<float>.Zero, body20.SceneObject.Material.Emissive);
            Assert.Equal(0f, body20.SceneObject.Material.EmissiveIntensity);
            Assert.Equal("PlantEquipment", body20.SceneObject.Material.Name);
            Assert.Equal(4, vm.SceneObjects.Count(ScenarioSceneGenerator.IsGeneratedObject));
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            Assert.True(vm.DeleteSelectedCommand.CanExecute(null));

            // Editing is restored: undo now works, removing the imported plant and its generated objects.
            vm.UndoCommand.Execute(null);
            Assert.Null(vm.Plant.Plant);
            Assert.DoesNotContain(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);
            Assert.Equal(new[] { cube }, vm.SceneObjects.ToArray());

            // Toggle command opens and closes playback mode again.
            vm.TogglePlaybackModeCommand.Execute(null);
            Assert.True(vm.IsPlaybackMode);
            vm.TogglePlaybackModeCommand.Execute(null);
            Assert.False(vm.IsPlaybackMode);
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public void EnteringPlaybackMode_PausesKeyframeAnimation_AndSyncStationsFromPlantCreatesGeneratedObjects()
    {
        var previousRecording = UndoRedoManager.Instance.RecordingEnabled;
        try
        {
            var vm = new MainViewModel(new SceneService());
            vm.Plant.AddZone();
            vm.Plant.AddLine();
            var station = vm.Plant.AddStation("eq.cnc.vmc850@1.2.0");
            Assert.NotNull(station);
            station!.Transform = Models.Plant.StationTransform.At(3000, 0, 4000);
            Assert.Single(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);

            vm.PlayAnimationCommand.Execute(null);
            Assert.True(vm.IsAnimating);

            vm.IsPlaybackMode = true;
            Assert.False(vm.IsAnimating); // keyframe playback paused on entering playback mode
            Assert.DoesNotContain(vm.SceneObjects, PlantSceneBuilder.IsPlantVisualObject);
            var root = Assert.Single(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);
            Assert.Equal("st_10", ScenarioSceneGenerator.GetStationId(root));
            var body = ScenarioSceneGenerator.FindStationBody(vm.SceneService, "st_10")!;
            Assert.Equal(3.0f, body.SceneObject.Transform.Position.X, 3);
            Assert.Equal(4.0f, body.SceneObject.Transform.Position.Z, 3);

            // SyncStationsFromPlant is idempotent while in playback mode.
            int countBefore = vm.SceneObjects.Count;
            vm.SyncStationsFromPlantCommand.Execute(null);
            Assert.Equal(countBefore, vm.SceneObjects.Count);
            Assert.Single(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);

            // Leaving playback keeps the generated station objects (still excluded from saves).
            vm.IsPlaybackMode = false;
            Assert.Single(vm.SceneObjects, ScenarioSceneGenerator.IsGeneratedObject);
            Assert.Empty(vm.SceneRootsForSave());
        }
        finally
        {
            UndoRedoManager.Instance.Clear();
            UndoRedoManager.Instance.RecordingEnabled = previousRecording;
        }
    }

    [Fact]
    public void Localization_PlaybackKeysExistInBothLanguages_AndDictionariesStayInSync()
    {
        string root = FindRepoRoot();
        var en = LoadStringKeys(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.en.axaml"));
        var zh = LoadStringKeys(Path.Combine(root, "VirtualPathCore", "Resources", "Localization", "Strings.zh-CN.axaml"));

        var onlyEn = en.Keys.Except(zh.Keys).OrderBy(k => k).ToList();
        var onlyZh = zh.Keys.Except(en.Keys).OrderBy(k => k).ToList();
        Assert.True(onlyEn.Count == 0 && onlyZh.Count == 0,
            $"Localization dictionaries drifted. Only EN: [{string.Join(", ", onlyEn)}], only zh-CN: [{string.Join(", ", onlyZh)}]");

        // Every state label used by the legend / presenter exists in both dictionaries and is non-empty.
        var required = PlaybackScenePresenter.States.Select(PlaybackScenePresenter.StateResourceKey).Concat(new[]
        {
            "ToolPlayback", "TipPlayback", "MenuPlayback", "MenuGenerateScenarioScene", "DockTabTimeline", "DockTabPlayback",
            "PlaybackEditingPausedHint", "PlaybackSourceHeader", "PlaybackPlay", "PlaybackPause",
            "PlaybackHighlightBottleneck", "PlaybackKpiEmpty", "PlaybackKpiNoData", "PlaybackKpiUtilization", "PlaybackKpiOee",
            "PlaybackKpiBlocked", "PlaybackKpiStarved", "PlaybackKpiCompleted", "PlaybackBottleneckBadge", "PlaybackRunSummary",
            "PlaybackRunSummaryNoKpi", "PlaybackEventsOnlySummary", "PlaybackStatusLoaded", "PlaybackErrRunIdRequired",
            "PlaybackErrSeedInvalid", "PlaybackErrServerUrlRequired", "PlaybackErrEventsPathRequired", "DlgGenerateScenarioScene",
            "DlgPlaybackRunJson", "DlgPlaybackEvents", "VmScenarioSceneGenerated", "VmScenarioSceneSynced", "ErrGenerateScenarioScene",
            "FtJson", "FtNdjson"
        }).Distinct().ToList();
        foreach (string key in required)
        {
            Assert.True(en.TryGetValue(key, out var enText) && !string.IsNullOrWhiteSpace(enText), $"Missing EN string '{key}'");
            Assert.True(zh.TryGetValue(key, out var zhText) && !string.IsNullOrWhiteSpace(zhText), $"Missing zh-CN string '{key}'");
        }

        // Every DynamicResource key referenced by the playback UI in MainWindow.axaml / AppMenu.axaml resolves to a string.
        string xaml = File.ReadAllText(Path.Combine(root, "VirtualPathCore", "Views", "MainWindow.axaml"))
                      + File.ReadAllText(Path.Combine(root, "VirtualPathCore", "Views", "Components", "AppMenu.axaml"));
        var used = Regex.Matches(xaml, "DynamicResource ([A-Za-z0-9_]+)").Select(m => m.Groups[1].Value).Distinct().ToList();
        var playbackUiKeys = used.Where(k => k.StartsWith("Playback", StringComparison.Ordinal)
                                             || k.StartsWith("DockTab", StringComparison.Ordinal)
                                             || k.StartsWith("TipPlayback", StringComparison.Ordinal)
                                             || k == "ToolPlayback" || k == "MenuPlayback" || k == "MenuGenerateScenarioScene").ToList();
        Assert.NotEmpty(playbackUiKeys);
        foreach (string key in playbackUiKeys)
        {
            Assert.True(en.ContainsKey(key), $"Playback UI references unknown EN key '{key}'");
            Assert.True(zh.ContainsKey(key), $"Playback UI references unknown zh-CN key '{key}'");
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

    private static Dictionary<string, string> LoadStringKeys(string path)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(path);
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var element in doc.Descendants().Where(e => e.Name.LocalName == "String"))
        {
            string? key = element.Attribute(x + "Key")?.Value;
            if (key != null) result[key] = element.Value;
        }
        return result;
    }
}
