using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Tests;

public class PlaybackScenePresenterTests
{
    private static (SceneService Scene, PlantLayout Plant, ScenarioV1 Scenario, EquipmentLibrary Library) CreateMachiningScene()
    {
        var scene = new SceneService();
        var scenario = ScenarioV1Json.Load(PlaybackTestData.FixturePath("scenario-machining.json"));
        var library = EquipmentLibrary.LoadDefault();
        var sync = ScenarioSceneGenerator.Sync(scene, scenario, library);
        return (scene, sync.Plant!, scenario, library);
    }

    [Fact]
    public void ColorFor_ProvidesSixDistinctStateColoursAndLegendKeys()
    {
        var states = PlaybackScenePresenter.States;
        Assert.Equal(6, states.Count);
        var colors = states.Select(PlaybackScenePresenter.ColorFor).ToList();
        Assert.Equal(6, colors.Distinct().Count());
        Assert.Equal(PlaybackScenePresenter.IdleColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Idle));
        Assert.Equal(PlaybackScenePresenter.SetupColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Setup));
        Assert.Equal(PlaybackScenePresenter.ProcessingColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Processing));
        Assert.Equal(PlaybackScenePresenter.BlockedColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Blocked));
        Assert.Equal(PlaybackScenePresenter.StarvedColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Starved));
        Assert.Equal(PlaybackScenePresenter.DownColor, PlaybackScenePresenter.ColorFor(PlaybackMachineState.Down));
        Assert.Equal(6, states.Select(PlaybackScenePresenter.StateResourceKey).Distinct().Count());
        Assert.Equal("PlaybackStateDown", PlaybackScenePresenter.StateResourceKey(PlaybackMachineState.Down));
    }

    [Fact]
    public void ApplyFrame_RecoloursStationBodiesHighlightsBottleneck_AndRestorePutsOriginalsBack()
    {
        var (scene, plant, scenario, library) = CreateMachiningScene();
        var bodies = new[] { "st_10", "st_20", "st_30", "st_40" }.ToDictionary(id => id, id => ScenarioSceneGenerator.FindStationBody(scene, id)!);
        var originals = bodies.ToDictionary(p => p.Key, p => (
            Albedo: p.Value.SceneObject.Material!.Albedo,
            Emissive: p.Value.SceneObject.Material.Emissive,
            Intensity: p.Value.SceneObject.Material.EmissiveIntensity,
            Name: p.Value.SceneObject.Material.Name));
        var rootCountBefore = scene.SceneObjects.Count;

        // Four stations with four different states at t = 0, all different at t = 5.
        var log = PlaybackTestData.Log(
            PlaybackTestData.EventLine(0, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"processing\""),
            PlaybackTestData.EventLine(0, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"blocked\""),
            PlaybackTestData.EventLine(0, SimEventTypes.MachineState, "st_30", SimEventEntityTypes.Machine, "\"state\":\"down\""),
            PlaybackTestData.EventLine(0, SimEventTypes.MachineState, "st_40", SimEventEntityTypes.Machine, "\"state\":\"starved\""),
            PlaybackTestData.EventLine(5, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "\"state\":\"idle\""),
            PlaybackTestData.EventLine(5, SimEventTypes.MachineState, "st_20", SimEventEntityTypes.Machine, "\"state\":\"processing\""),
            PlaybackTestData.EventLine(5, SimEventTypes.MachineState, "st_30", SimEventEntityTypes.Machine, "\"state\":\"setup\""),
            PlaybackTestData.EventLine(5, SimEventTypes.MachineState, "st_40", SimEventEntityTypes.Machine, "\"state\":\"blocked\""));
        var engine = new PlaybackEngine(log, PlaybackLayout.FromPlant(plant, library, scenario));

        var presenter = new PlaybackScenePresenter(scene);
        Assert.Empty(presenter.BoundStationIds);
        presenter.Enter();
        Assert.Equal(4, presenter.BoundStationIds.Count);
        Assert.Equal(0, presenter.MarkerPoolSize);

        var frame0 = engine.CurrentFrame;
        presenter.ApplyFrame(frame0, highlightBottlenecks: true, bottleneckStationIds: new[] { "st_20" });

        Assert.Equal(PlaybackScenePresenter.ProcessingColor, bodies["st_10"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.BlockedColor, bodies["st_20"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.DownColor, bodies["st_30"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.StarvedColor, bodies["st_40"].SceneObject.Material!.Albedo);

        // Normal states use their own colour as a faint emissive; the bottleneck gets the golden glow.
        var mat10 = bodies["st_10"].SceneObject.Material!;
        Assert.Equal(new Vector3D<float>(PlaybackScenePresenter.ProcessingColor.X, PlaybackScenePresenter.ProcessingColor.Y, PlaybackScenePresenter.ProcessingColor.Z), mat10.Emissive);
        Assert.Equal(PlaybackScenePresenter.StateEmissiveIntensity, mat10.EmissiveIntensity, 3);
        var mat20 = bodies["st_20"].SceneObject.Material!;
        Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, mat20.Emissive);
        Assert.Equal(PlaybackScenePresenter.BottleneckEmissiveIntensity, mat20.EmissiveIntensity, 3);
        Assert.Equal("Playback_Blocked", mat20.Name);

        // Toggling the bottleneck highlight off removes the golden emissive but keeps the state colour.
        presenter.ApplyFrame(frame0, highlightBottlenecks: false, bottleneckStationIds: new[] { "st_20" });
        mat20 = bodies["st_20"].SceneObject.Material!;
        Assert.Equal(PlaybackScenePresenter.BlockedColor, mat20.Albedo);
        Assert.Equal(PlaybackScenePresenter.BlockedColor.X, mat20.Emissive.X, 3);
        Assert.Equal(PlaybackScenePresenter.StateEmissiveIntensity, mat20.EmissiveIntensity, 3);

        // State transition at t = 5.
        engine.Seek(5);
        presenter.ApplyFrame(engine.CurrentFrame, highlightBottlenecks: true, bottleneckStationIds: new[] { "st_20" });
        Assert.Equal(PlaybackScenePresenter.IdleColor, bodies["st_10"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.ProcessingColor, bodies["st_20"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.BottleneckEmissive, bodies["st_20"].SceneObject.Material!.Emissive);
        Assert.Equal(PlaybackScenePresenter.SetupColor, bodies["st_30"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.BlockedColor, bodies["st_40"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.BottleneckEmissiveIntensity, bodies["st_20"].SceneObject.Material!.EmissiveIntensity, 3);

        // Seeking back restores the earlier colouring deterministically.
        engine.Seek(0);
        presenter.ApplyFrame(engine.CurrentFrame, highlightBottlenecks: true, bottleneckStationIds: new[] { "st_20" });
        Assert.Equal(PlaybackScenePresenter.ProcessingColor, bodies["st_10"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.StarvedColor, bodies["st_40"].SceneObject.Material!.Albedo);
        Assert.Equal(PlaybackScenePresenter.BlockedColor, bodies["st_20"].SceneObject.Material!.Albedo);

        // Leaving playback restores every original material and removes markers.
        presenter.RestoreAndClear();
        Assert.Empty(presenter.BoundStationIds);
        foreach (var pair in bodies)
        {
            var material = pair.Value.SceneObject.Material!;
            var original = originals[pair.Key];
            Assert.Equal(original.Albedo, material.Albedo);
            Assert.Equal(original.Emissive, material.Emissive);
            Assert.Equal(original.Intensity, material.EmissiveIntensity);
            Assert.Equal(original.Name, material.Name);
        }
        Assert.Equal(rootCountBefore, scene.SceneObjects.Count);
    }

    [Fact]
    public void ApplyFrame_PoolsAtMost60JobMarkers_FollowsJobsAndHidesUnusedMarkers()
    {
        var (scene, plant, scenario, library) = CreateMachiningScene();
        var layout = PlaybackLayout.FromPlant(plant, library, scenario);
        var presenter = new PlaybackScenePresenter(scene);
        presenter.Enter();
        Assert.Equal(4, presenter.BoundStationIds.Count);

        // 80 jobs all arrive and start at st_10 at t = 0 and never finish in this log snippet.
        var lines = new List<string>();
        for (int i = 0; i < 80; i++)
        {
            lines.Add(PlaybackTestData.EventLine(0, SimEventTypes.JobArrive, $"job_{i}", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""));
            lines.Add(PlaybackTestData.EventLine(0, SimEventTypes.JobStart, $"job_{i}", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""));
        }
        var engine = new PlaybackEngine(PlaybackTestData.Log(lines.ToArray()), layout);
        var frame = engine.CurrentFrame;
        Assert.Equal(80, frame.ActiveJobs.Count);

        presenter.ApplyFrame(frame);

        Assert.Equal(PlaybackScenePresenter.MaxJobMarkers, presenter.MarkerPoolSize);
        Assert.Equal(60, presenter.MarkerPoolSize);
        var markers = scene.SceneObjects.Where(PlaybackScenePresenter.IsJobMarker).ToList();
        Assert.Equal(60, markers.Count);
        Assert.All(markers, marker =>
        {
            Assert.False(marker.IsVisibleInTree);
            Assert.True(marker.SceneObject.Active);
            Assert.True(ScenarioSceneGenerator.IsGeneratedObject(marker));
            Assert.True(scene.IsAnimatedOrDescendant(marker.SceneObject)); // "DynamicTransform": rendered unbatched every frame
            Assert.Equal("st_10", PlaybackScenePresenter.GetMarkerStationId(marker));
            Assert.Equal(PlaybackScenePresenter.JobMarkerColor, marker.SceneObject.Material!.Albedo);
            Assert.Equal(PlaybackScenePresenter.JobMarkerEmissive, marker.SceneObject.Material.Emissive);
            Assert.Equal(PlaybackScenePresenter.JobMarkerEmissiveIntensity, marker.SceneObject.Material.EmissiveIntensity, 3);
            Assert.Equal(PlaybackScenePresenter.JobMarkerScale, marker.SceneObject.Transform.Scale.X, 3);
        });
        var st10Anchor = layout.FindStation("st_10")!.Position;
        for (int i = 0; i < 60; i++)
            Assert.Equal(st10Anchor, markers[i].SceneObject.Transform.Position);

        // A second frame with two active jobs at different stations reuses the pool, moves two markers and hides the rest.
        var log2 = PlaybackTestData.Log(
            PlaybackTestData.EventLine(0, SimEventTypes.JobArrive, "job_a", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            PlaybackTestData.EventLine(0, SimEventTypes.JobStart, "job_a", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            PlaybackTestData.EventLine(5, SimEventTypes.JobFinish, "job_a", SimEventEntityTypes.Job, "\"stationId\":\"st_10\""),
            PlaybackTestData.EventLine(0, SimEventTypes.JobArrive, "job_b", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            PlaybackTestData.EventLine(0, SimEventTypes.JobStart, "job_b", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""),
            PlaybackTestData.EventLine(5, SimEventTypes.JobFinish, "job_b", SimEventEntityTypes.Job, "\"stationId\":\"st_20\""));
        var engine2 = new PlaybackEngine(log2, layout);
        engine2.Seek(1);
        Assert.Equal(2, engine2.CurrentFrame.ActiveJobs.Count);
        presenter.ApplyFrame(engine2.CurrentFrame);

        Assert.Equal(60, presenter.MarkerPoolSize); // pool reused, no new markers
        Assert.Equal(60, scene.SceneObjects.Count(PlaybackScenePresenter.IsJobMarker));
        Assert.Equal(2, markers.Count(m => m.SceneObject.Active));
        Assert.Equal(layout.FindStation("st_10")!.Position, markers[0].SceneObject.Transform.Position);
        Assert.Equal(layout.FindStation("st_20")!.Position, markers[1].SceneObject.Transform.Position);
        Assert.Equal("st_10", PlaybackScenePresenter.GetMarkerStationId(markers[0]));
        Assert.Equal("st_20", PlaybackScenePresenter.GetMarkerStationId(markers[1]));
        Assert.Equal("Job job_a", markers[0].Name);
        Assert.Equal("Job job_b", markers[1].Name);

        // No active jobs → all pooled markers hidden.
        engine2.Seek(5);
        Assert.Empty(engine2.CurrentFrame.ActiveJobs);
        presenter.ApplyFrame(engine2.CurrentFrame);
        Assert.All(markers, m => Assert.False(m.SceneObject.Active));

        // Leaving playback removes the marker pool from the scene.
        presenter.RestoreAndClear();
        Assert.Equal(0, presenter.MarkerPoolSize);
        Assert.DoesNotContain(scene.SceneObjects, PlaybackScenePresenter.IsJobMarker);
        Assert.Equal(4, scene.SceneObjects.Count); // only the generated station roots remain
    }

    [Fact]
    public void ClickHelpers_ResolveStationsFromRootsPadsBodiesAndJobMarkers()
    {
        var (scene, plant, scenario, library) = CreateMachiningScene();
        var root = scene.SceneObjects.Single(vm => ScenarioSceneGenerator.IsGeneratedObject(vm)
            && vm.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker) == "st_20");
        var body = ScenarioSceneGenerator.FindStationBody(scene, "st_20")!;
        var pad = root.Children.Single(c => ScenarioSceneGenerator.GetSpecKind(c) == ScenarioSceneGenerator.ClearancePadKind);
        var userCube = scene.AddCube("User cube");

        Assert.Equal("st_20", PlaybackScenePresenter.GetStationId(root));
        Assert.Equal("st_20", PlaybackScenePresenter.GetStationId(body));
        Assert.Equal("st_20", PlaybackScenePresenter.GetStationId(pad));
        Assert.Null(PlaybackScenePresenter.GetStationId(userCube));
        Assert.Null(PlaybackScenePresenter.GetStationId(null));
        Assert.False(PlaybackScenePresenter.IsJobMarker(userCube));
        Assert.Null(PlaybackScenePresenter.GetMarkerStationId(userCube));
        Assert.Null(PlaybackScenePresenter.GetMarkerStationId(body));
        Assert.Equal("PlaybackJobMarker", PlaybackScenePresenter.JobMarkerMarker);
        Assert.Equal("PlaybackMarkerStationId", PlaybackScenePresenter.MarkerStationProperty);

        // A job marker reports the station of the job it currently represents.
        var presenter = new PlaybackScenePresenter(scene);
        presenter.Enter();
        var log = PlaybackTestData.Log(
            PlaybackTestData.EventLine(0, SimEventTypes.JobArrive, "job_1", SimEventEntityTypes.Job, "\"stationId\":\"st_30\""));
        var engine = new PlaybackEngine(log, PlaybackLayout.FromPlant(plant, library, scenario));
        presenter.ApplyFrame(engine.CurrentFrame);
        var marker = scene.SceneObjects.Single(PlaybackScenePresenter.IsJobMarker);
        Assert.Equal("st_30", PlaybackScenePresenter.GetMarkerStationId(marker));
        Assert.Null(PlaybackScenePresenter.GetStationId(marker));
        presenter.RestoreAndClear();
        Assert.Contains(userCube, scene.SceneObjects);
    }

    [Fact]
    public void Enter_WithoutGeneratedStations_IsSafe_AndEmptyFrameDoesNotCreateMarkers()
    {
        var scene = new SceneService();
        var presenter = new PlaybackScenePresenter(scene);
        presenter.Enter();
        Assert.Empty(presenter.BoundStationIds);
        var engine = new PlaybackEngine(PlaybackEventLog.Empty, PlaybackTestData.Layout4());
        presenter.ApplyFrame(engine.CurrentFrame);
        Assert.Equal(0, presenter.MarkerPoolSize);
        Assert.Empty(scene.SceneObjects);
        presenter.RestoreAndClear();
        Assert.Empty(scene.SceneObjects);
    }
}
