using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Binds a <see cref="PlaybackFrame"/> to the 3D scene: recolours generated scenario station bodies by machine
/// state (idle grey / setup yellow / processing green / blocked orange / starved blue / down red), highlights
/// bottleneck stations with a golden emissive glow and moves pooled job markers (small emissive spheres, capped at
/// <see cref="MaxJobMarkers"/>) between station anchors. UI-free and testable on a headless <see cref="SceneService"/>.
/// </summary>
public sealed class PlaybackScenePresenter
{
    /// <summary>Custom property marking pooled job marker objects.</summary>
    public const string JobMarkerMarker = "PlaybackJobMarker";

    /// <summary>Custom property on a job marker holding the station it currently belongs to (for station picking).</summary>
    public const string MarkerStationProperty = "PlaybackMarkerStationId";

    /// <summary>Custom property telling the renderer/batcher that the object moves independently of keyframes.</summary>
    public const string DynamicTransformMarker = "DynamicTransform";

    /// <summary>Upper bound of visible job markers; extra active jobs are not drawn.</summary>
    public const int MaxJobMarkers = 60;

    public const float JobMarkerScale = 0.45f;
    public const float StateEmissiveIntensity = 0.12f;
    public const float BottleneckEmissiveIntensity = 1.6f;
    public const float JobMarkerEmissiveIntensity = 1.4f;

    public static readonly Vector4D<float> IdleColor = new(0.54f, 0.56f, 0.60f, 1f);
    public static readonly Vector4D<float> SetupColor = new(0.90f, 0.76f, 0.16f, 1f);
    public static readonly Vector4D<float> ProcessingColor = new(0.18f, 0.80f, 0.44f, 1f);
    public static readonly Vector4D<float> BlockedColor = new(0.95f, 0.55f, 0.16f, 1f);
    public static readonly Vector4D<float> StarvedColor = new(0.23f, 0.51f, 0.96f, 1f);
    public static readonly Vector4D<float> DownColor = new(0.90f, 0.28f, 0.30f, 1f);

    public static readonly Vector3D<float> BottleneckEmissive = new(1.0f, 0.82f, 0.18f);
    public static readonly Vector4D<float> JobMarkerColor = new(0.95f, 0.98f, 1.0f, 1f);
    public static readonly Vector3D<float> JobMarkerEmissive = new(0.25f, 0.85f, 1.0f);

    private static readonly PlaybackMachineState[] AllStates =
    {
        PlaybackMachineState.Idle, PlaybackMachineState.Setup, PlaybackMachineState.Processing,
        PlaybackMachineState.Blocked, PlaybackMachineState.Starved, PlaybackMachineState.Down
    };

    private sealed class BodySlot
    {
        public SceneObjectViewModel Object = null!;
        public Vector4D<float> Albedo;
        public Vector3D<float> Emissive;
        public float EmissiveIntensity;
        public float Metallic;
        public float Roughness;
        public string Name = "";
        public PlaybackMachineState? AppliedState;
        public bool AppliedBottleneck;
        public bool HasApplied;
    }

    private readonly SceneService _scene;
    private readonly Dictionary<string, BodySlot> _bodies = new(StringComparer.Ordinal);
    private readonly HashSet<string> _bottleneckSet = new(StringComparer.Ordinal);
    private readonly List<SceneObjectViewModel> _markers = new();
    private bool _attached;

    public PlaybackScenePresenter(SceneService scene)
    {
        _scene = scene ?? throw new ArgumentNullException(nameof(scene));
    }

    /// <summary>Station ids whose generated body box is currently bound by the presenter.</summary>
    public IReadOnlyCollection<string> BoundStationIds => _bodies.Keys;

    /// <summary>Number of pooled job markers created so far (visible + hidden).</summary>
    public int MarkerPoolSize => _markers.Count;

    public static IReadOnlyList<PlaybackMachineState> States => AllStates;

    public static Vector4D<float> ColorFor(PlaybackMachineState state) => state switch
    {
        PlaybackMachineState.Setup => SetupColor,
        PlaybackMachineState.Processing => ProcessingColor,
        PlaybackMachineState.Blocked => BlockedColor,
        PlaybackMachineState.Starved => StarvedColor,
        PlaybackMachineState.Down => DownColor,
        _ => IdleColor
    };

    /// <summary>Localization resource key of a state label (legend / tooltips).</summary>
    public static string StateResourceKey(PlaybackMachineState state) => state switch
    {
        PlaybackMachineState.Setup => "PlaybackStateSetup",
        PlaybackMachineState.Processing => "PlaybackStateProcessing",
        PlaybackMachineState.Blocked => "PlaybackStateBlocked",
        PlaybackMachineState.Starved => "PlaybackStateStarved",
        PlaybackMachineState.Down => "PlaybackStateDown",
        _ => "PlaybackStateIdle"
    };

    /// <summary>True for a pooled job marker object.</summary>
    public static bool IsJobMarker(SceneObjectViewModel? vm)
        => vm != null && vm.SceneObject.GetCustomProperty<string>(JobMarkerMarker) != null;

    /// <summary>Station id bound to a generated station object (body / pad / station root) or null.</summary>
    public static string? GetStationId(SceneObjectViewModel? vm) => ScenarioSceneGenerator.GetStationId(vm);

    /// <summary>Station id currently stored on a job marker (for click selection), or null.</summary>
    public static string? GetMarkerStationId(SceneObjectViewModel? vm)
    {
        if (!IsJobMarker(vm)) return null;
        var id = vm!.SceneObject.GetCustomProperty<string>(MarkerStationProperty);
        return string.IsNullOrEmpty(id) ? null : id;
    }

    /// <summary>
    /// Bind generated station bodies currently in the scene and remember their original material values so
    /// <see cref="RestoreAndClear"/> can undo the playback colouring.
    /// </summary>
    public void Enter()
    {
        RestoreAndClear();
        foreach (var root in _scene.SceneObjects)
        {
            if (!ScenarioSceneGenerator.IsGeneratedObject(root)) continue;
            string? stationId = root.SceneObject.GetCustomProperty<string>(ScenarioSceneGenerator.StationIdMarker);
            if (string.IsNullOrEmpty(stationId)) continue;
            foreach (var child in root.Children)
            {
                if (!string.Equals(ScenarioSceneGenerator.GetSpecKind(child), ScenarioSceneGenerator.StationBodyKind, StringComparison.Ordinal))
                    continue;
                var material = child.SceneObject.Material;
                if (material == null) continue;
                _bodies[stationId!] = new BodySlot
                {
                    Object = child,
                    Albedo = material.Albedo,
                    Emissive = material.Emissive,
                    EmissiveIntensity = material.EmissiveIntensity,
                    Metallic = material.Metallic,
                    Roughness = material.Roughness,
                    Name = material.Name
                };
                break;
            }
        }
        _attached = true;
    }

    /// <summary>Recolour station bodies and position the pooled job markers for <paramref name="frame"/>.</summary>
    public void ApplyFrame(PlaybackFrame? frame, bool highlightBottlenecks = false, IReadOnlyCollection<string>? bottleneckStationIds = null)
    {
        if (frame == null) return;
        if (!_attached) Enter();

        _bottleneckSet.Clear();
        if (highlightBottlenecks && bottleneckStationIds != null)
        {
            foreach (var id in bottleneckStationIds)
                if (!string.IsNullOrEmpty(id)) _bottleneckSet.Add(id);
        }

        bool renderDirty = false;
        for (int i = 0; i < frame.Stations.Count; i++)
        {
            var status = frame.Stations[i];
            if (!_bodies.TryGetValue(status.StationId, out var slot)) continue;
            var material = slot.Object.SceneObject.Material;
            if (material == null) continue;
            bool bottleneck = highlightBottlenecks && _bottleneckSet.Contains(status.StationId);
            if (slot.HasApplied && slot.AppliedState == status.State && slot.AppliedBottleneck == bottleneck)
                continue;
            var color = ColorFor(status.State);
            material.Albedo = color;
            material.Emissive = bottleneck ? BottleneckEmissive : new Vector3D<float>(color.X, color.Y, color.Z);
            material.EmissiveIntensity = bottleneck ? BottleneckEmissiveIntensity : StateEmissiveIntensity;
            material.Metallic = 0.1f;
            material.Roughness = 0.55f;
            material.Name = "Playback_" + status.State;
            slot.AppliedState = status.State;
            slot.AppliedBottleneck = bottleneck;
            slot.HasApplied = true;
            renderDirty = true;
        }

        int wanted = Math.Min(frame.ActiveJobs.Count, MaxJobMarkers);
        EnsureMarkerPool(wanted);
        for (int i = 0; i < wanted; i++)
        {
            var job = frame.ActiveJobs[i];
            var marker = _markers[i];
            marker.SceneObject.Transform.Position = job.Position;
            marker.SceneObject.Active = true;
            marker.SceneObject.SetCustomProperty(MarkerStationProperty, job.StationId ?? "");
            string name = "Job " + job.JobId;
            if (!string.Equals(marker.SceneObject.Name, name, StringComparison.Ordinal))
                marker.SceneObject.Name = name;
        }
        for (int i = wanted; i < _markers.Count; i++)
            _markers[i].SceneObject.Active = false;

        if (renderDirty) _scene.InvalidateRenderCache();
        _scene.Invalidate();
    }

    /// <summary>Restore original station materials and remove the job marker pool from the scene.</summary>
    public void RestoreAndClear()
    {
        bool changed = false;
        foreach (var slot in _bodies.Values)
        {
            var material = slot.Object.SceneObject.Material;
            if (material != null && slot.HasApplied)
            {
                material.Albedo = slot.Albedo;
                material.Emissive = slot.Emissive;
                material.EmissiveIntensity = slot.EmissiveIntensity;
                material.Metallic = slot.Metallic;
                material.Roughness = slot.Roughness;
                material.Name = slot.Name;
                changed = true;
            }
        }
        _bodies.Clear();
        _bottleneckSet.Clear();
        _attached = false;

        if (_markers.Count > 0)
        {
            foreach (var marker in _markers)
            {
                if (_scene.SceneObjects.Contains(marker))
                    _scene.RemoveObject(marker);
            }
            _markers.Clear();
            changed = true;
        }
        if (changed)
        {
            _scene.InvalidateRenderCache();
            _scene.Invalidate();
        }
    }

    /// <summary>Forget cached bodies and markers without restoring materials (used before rebuilding visuals).</summary>
    public void Detach()
    {
        _bodies.Clear();
        _bottleneckSet.Clear();
        _attached = false;
        if (_markers.Count > 0)
        {
            foreach (var marker in _markers)
            {
                if (_scene.SceneObjects.Contains(marker))
                    _scene.RemoveObject(marker);
            }
            _markers.Clear();
        }
    }

    private void EnsureMarkerPool(int wanted)
    {
        while (_markers.Count < wanted)
        {
            var marker = SceneObjectViewModel.CreateSphere("Playback job");
            marker.IsVisibleInTree = false;
            marker.IsExpanded = false;
            var sceneObject = marker.SceneObject;
            sceneObject.SetCustomProperty(ScenarioSceneGenerator.GeneratedMarker, "1");
            sceneObject.SetCustomProperty(JobMarkerMarker, "1");
            sceneObject.SetCustomProperty(DynamicTransformMarker, "1");
            sceneObject.Transform.Scale = new Vector3D<float>(JobMarkerScale, JobMarkerScale, JobMarkerScale);
            var material = sceneObject.Material;
            if (material != null)
            {
                material.Name = "PlaybackJob";
                material.Albedo = JobMarkerColor;
                material.Emissive = JobMarkerEmissive;
                material.EmissiveIntensity = JobMarkerEmissiveIntensity;
                material.Metallic = 0.1f;
                material.Roughness = 0.35f;
            }
            _scene.AddExisting(marker);
            _markers.Add(marker);
        }
    }
}
