using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Media;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

/// <summary>
/// PLC closed-loop scenario simulation window: pulls examples and run results from <c>virtual-path-sim</c>
/// (<c>/api/v1/plc/*</c>), renders the plant devices (cylinders, vision stations, conveyors, output cabinet) in
/// its own OpenGL viewport and replay-animates them along the run trace (play/pause, scrub, step one scan, speed).
/// </summary>
public partial class PlcSimulationWindow : Window
{
    private static readonly double[] SpeedValues = { 0.25, 0.5, 1.0, 2.0, 4.0 };
    private static readonly string[] SpeedLabels = { "0.25×", "0.5×", "1×", "2×", "4×" };

    private readonly PlcScenarioClient _client = new();
    private readonly PlcSimulationViewModel _playback = new(new AvaloniaPlaybackClock());
    private readonly SceneService _sceneService = new();
    private SimpleDrawingService? _drawingService;
    private PlcSimulationScene? _simScene;
    private IReadOnlyList<PlcExampleSummary> _examples = Array.Empty<PlcExampleSummary>();
    private bool _rendererReady;
    private bool _closed;
    private int _loadVersion;
    private bool _updatingSlider;
    private bool _updatingSpeed;
    private bool _initialized;

    public PlcSimulationWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);

        PlcRenderer.OnLoad += OnPlcRendererLoaded;
        PlcRenderer.OnUnload += OnPlcRendererUnloaded;
        PlcRenderer.OnUpdate += OnPlcRendererUpdate;
        PlcRenderer.OnRender += OnPlcRendererRender;
        PlcRenderer.OnMouseDown += (x, y) => _drawingService?.OnMouseDown(x, y);
        PlcRenderer.OnMouseUp += () => _drawingService?.OnMouseUp();
        PlcRenderer.OnMouseMove += (x, y) => _drawingService?.OnMouseMove(x, y);
        PlcRenderer.OnScroll += delta => _drawingService?.OnScroll(delta);
        PlcRenderer.OnRightMouseDown += (x, y) => _drawingService?.OnRightMouseDown(x, y);
        PlcRenderer.OnRightMouseUp += () => _drawingService?.OnRightMouseUp();

        _playback.FrameChanged += OnPlaybackFrame;
        _playback.StateChanged += OnPlaybackStateChanged;
        LocalizationService.Instance.LanguageChanged += OnPlcLanguageChanged;
        Closed += OnPlcWindowClosed;

        _updatingSpeed = true;
        try
        {
            PlcSpeedCombo.ItemsSource = SpeedLabels;
            PlcSpeedCombo.SelectedIndex = 2;
        }
        finally
        {
            _updatingSpeed = false;
        }
        UpdatePlayButton();
    }

    private string CurrentBaseUrl => string.IsNullOrWhiteSpace(PlcUrlBox.Text) ? "http://localhost:8090" : PlcUrlBox.Text!.Trim();

    // ---- Renderer host -------------------------------------------------------------------------------------------

    private void OnPlcRendererLoaded()
    {
        if (!_rendererReady)
        {
            _drawingService = new SimpleDrawingService();
            _drawingService.Load(new object[] { PlcRenderer, _sceneService });
            _drawingService.SetCameraFov(45f);
            _rendererReady = true;
        }
        ApplyCameraPose();
        PlcRenderer.RequestRender();
    }

    private void OnPlcRendererUnloaded()
    {
        _drawingService?.Unload();
        _drawingService = null;
        _rendererReady = false;
    }

    private void OnPlcRendererUpdate(double deltaSeconds) => _drawingService?.Update(deltaSeconds);

    private void OnPlcRendererRender(double deltaSeconds) => _drawingService?.Render(deltaSeconds);

    private void ApplyCameraPose()
    {
        if (_drawingService == null || _simScene == null || !_simScene.IsBuilt)
            return;
        PlcCameraPose pose = _simScene.CameraPose;
        _drawingService.SetCameraPose(pose.Target, pose.Distance, pose.PitchDegrees, pose.YawDegrees);
    }

    // ---- Window lifecycle ----------------------------------------------------------------------------------------

    private void OnPlcWindowOpened(object? sender, EventArgs e)
    {
        if (_initialized)
            return;
        _initialized = true;
        SafeUiAction.Run(() => LoadExamplesAsync(autoRun: true), OnPlcActionError);
    }

    private void OnPlcWindowClosed(object? sender, EventArgs e)
    {
        if (_closed)
            return;
        _closed = true;
        _loadVersion++;
        LocalizationService.Instance.LanguageChanged -= OnPlcLanguageChanged;
        _playback.FrameChanged -= OnPlaybackFrame;
        _playback.StateChanged -= OnPlaybackStateChanged;
        _playback.Dispose();
        _simScene?.Clear();
        _drawingService?.Unload();
        _drawingService = null;
    }

    private void OnPlcLanguageChanged()
    {
        UpdatePlayButton();
        if (_playback.CurrentFrame is { } frame)
            UpdateHud(frame);
    }

    // ---- SIM data source -----------------------------------------------------------------------------------------

    private void OnPlcRefreshExamples(object? sender, RoutedEventArgs e)
        => SafeUiAction.Run(() => LoadExamplesAsync(autoRun: false), OnPlcActionError);

    private void OnPlcRun(object? sender, RoutedEventArgs e)
        => SafeUiAction.Run(RunSelectedAsync, OnPlcActionError);

    private void OnPlcActionError(Exception ex)
    {
        if (_closed)
            return;
        SetStatus(LocalizationService.Instance["PlcLoadFailedPrefix"] + ex.Message, "AccentRedBrush");
    }

    private async Task LoadExamplesAsync(bool autoRun)
    {
        int version = ++_loadVersion;
        string baseUrl = CurrentBaseUrl;
        SetStatus(LocalizationService.Instance["PlcLoadingExamples"], "TextSecondaryBrush");
        IReadOnlyList<PlcExampleSummary> examples = await _client.GetExamplesAsync(baseUrl);
        if (_closed || version != _loadVersion)
            return;
        _examples = examples;
        PopulateExamples(examples);
        if (examples.Count == 0)
        {
            SetStatus(LocalizationService.Instance["PlcNoExamples"], "AccentRedBrush");
            return;
        }
        if (autoRun)
            await RunSelectedAsync();
        else
            SetStatus("", "TextSecondaryBrush");
    }

    private void PopulateExamples(IReadOnlyList<PlcExampleSummary> examples)
    {
        int previous = PlcExampleCombo.SelectedIndex;
        PlcExampleCombo.ItemsSource = examples
            .Select(e => string.IsNullOrWhiteSpace(e.Name) ? e.Id : $"{e.Name}  ·  {e.Id}")
            .ToList();
        int target = -1;
        for (int i = 0; i < examples.Count; i++)
        {
            if (string.Equals(examples[i].Id, "closed-loop-cylinder-sort", StringComparison.Ordinal))
            {
                target = i;
                break;
            }
        }
        if (target < 0)
            target = previous >= 0 && previous < examples.Count ? previous : 0;
        PlcExampleCombo.SelectedIndex = examples.Count > 0 ? target : -1;
    }

    private async Task RunSelectedAsync()
    {
        int index = PlcExampleCombo.SelectedIndex;
        if (index < 0 || index >= _examples.Count)
        {
            SetStatus(LocalizationService.Instance["PlcNoExamples"], "AccentRedBrush");
            return;
        }
        string exampleId = _examples[index].Id;
        int version = ++_loadVersion;
        string baseUrl = CurrentBaseUrl;
        SetStatus(LocalizationService.Instance["PlcLoadingRun"], "TextSecondaryBrush");
        _playback.Pause();

        PlcExampleRun example = await _client.RunExampleAsync(baseUrl, exampleId);
        if (_closed || version != _loadVersion)
            return;

        var engine = new PlcPlaybackEngine(example.Document, example.Result);
        _simScene ??= new PlcSimulationScene(_sceneService);
        _simScene.Build(example.Document, example.Result);
        ApplyCameraPose();

        _updatingSlider = true;
        try
        {
            PlcTimelineSlider.Minimum = 0;
            PlcTimelineSlider.Maximum = Math.Max(1.0, engine.DurationMs);
            PlcTimelineSlider.Value = 0;
            PlcTimelineSlider.IsEnabled = true;
        }
        finally
        {
            _updatingSlider = false;
        }

        PlcEmptyHintPanel.IsVisible = false;
        PlcKpiText.Text = BuildKpiText(example.Document, example.Result);
        _playback.Load(engine);
        _playback.Play();

        string displayName = string.IsNullOrWhiteSpace(example.Document.Name) ? exampleId : example.Document.Name!;
        SetStatus(string.Format(CultureInfo.CurrentCulture, LocalizationService.Instance["PlcLoadedFormat"],
            displayName, engine.ScanCount, example.Result.Trace.Count), "AccentGreenBrush");
    }

    private void SetStatus(string text, string brushKey)
    {
        PlcStatusText.Text = text;
        if (Application.Current?.TryFindResource(brushKey, out object? resource) == true && resource is IBrush brush)
            PlcStatusText.Foreground = brush;
    }

    // ---- Playback controls ---------------------------------------------------------------------------------------

    private void OnPlcPlayPause(object? sender, RoutedEventArgs e) => _playback.TogglePlay();

    private void OnPlcRestart(object? sender, RoutedEventArgs e) => _playback.Restart();

    private void OnPlcStepScan(object? sender, RoutedEventArgs e) => _playback.StepScan();

    private void OnPlcTimelineChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updatingSlider || !_playback.HasScenario)
            return;
        _playback.Seek(e.NewValue);
    }

    private void OnPlcSpeedChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingSpeed)
            return;
        int index = PlcSpeedCombo.SelectedIndex;
        if (index >= 0 && index < SpeedValues.Length)
            _playback.SetSpeed(SpeedValues[index]);
    }

    private void OnPlaybackStateChanged() => UpdatePlayButton();

    private void UpdatePlayButton()
    {
        var loc = LocalizationService.Instance;
        bool playing = _playback.IsPlaying;
        PlcPlayPauseText.Text = loc[playing ? "PlcPause" : "PlcPlay"];
        if (Application.Current?.TryFindResource(playing ? "IconPause" : "IconPlay", out object? icon) == true
            && icon is Geometry geometry)
        {
            PlcPlayPauseIcon.Data = geometry;
        }
    }

    private void OnPlaybackFrame(PlcPlaybackFrame frame)
    {
        if (_closed)
            return;
        _simScene?.ApplyFrame(frame);
        UpdateHud(frame);
    }

    private void UpdateHud(PlcPlaybackFrame frame)
    {
        var loc = LocalizationService.Instance;
        int scanNumber = Math.Min(frame.ScanIndex + 1, Math.Max(1, _playback.ScanCount));
        PlcHudText.Text = string.Format(CultureInfo.InvariantCulture, loc["PlcHudFormat"], frame.TimeMs, scanNumber,
            _playback.ScanCount);
        PlcTimeText.Text = string.Format(CultureInfo.InvariantCulture, loc["PlcTimeFormat"], frame.TimeMs, _playback.DurationMs);

        var deviceLines = new List<string>();
        foreach (PlcDeviceFrame device in frame.Devices)
        {
            string kind = (device.Kind ?? "").ToUpperInvariant();
            string detail = kind == PlcDeviceDocument.KindCylinder
                ? string.Format(CultureInfo.InvariantCulture, "pos {0:0}%", device.Position * 100f)
                : kind == PlcDeviceDocument.KindConveyor
                    ? string.Format(CultureInfo.InvariantCulture, "run {0:0} ms", device.RunElapsedMs)
                    : string.Format(CultureInfo.InvariantCulture, "{0:0} ms", device.StateElapsedMs);
            deviceLines.Add(string.Format(CultureInfo.InvariantCulture, "{0,-7} {1,-11} {2}", device.DeviceId, device.State, detail));
        }
        PlcDevicesText.Text = deviceLines.Count > 0 ? string.Join("\n", deviceLines) : loc["PlcNoDevices"];

        var outputLines = new List<string>();
        foreach (string address in frame.OutputAddresses)
            outputLines.Add(string.Format(CultureInfo.InvariantCulture, "{0,-6} {1}", address, frame.Bit(address) ? "ON" : "OFF"));
        PlcOutputsText.Text = outputLines.Count > 0 ? string.Join("\n", outputLines) : "—";

        if (!_updatingSlider)
        {
            _updatingSlider = true;
            try
            {
                PlcTimelineSlider.Value = Math.Clamp(frame.TimeMs, 0.0, Math.Max(1.0, PlcTimelineSlider.Maximum));
            }
            finally
            {
                _updatingSlider = false;
            }
        }
    }

    private static string BuildKpiText(PlcScenarioDocument document, PlcRunResult result)
    {
        var lines = new List<string>
        {
            string.Format(CultureInfo.InvariantCulture, "scan   {0} x {1:0} ms   duration {2:0} ms", result.ScanCount,
                result.ScanCycleMs, result.DurationMs),
            string.Format(CultureInfo.InvariantCulture, "rungs  {0}   events {1}", document.RungCount, document.EventCount)
        };
        foreach (PlcPlantStat stat in result.PlantStats)
        {
            string kind = (stat.Kind ?? "").ToUpperInvariant();
            lines.Add(string.Format(CultureInfo.InvariantCulture, "{0}  {1}  {2}", stat.DeviceId, stat.Kind, stat.State));
            if (kind == PlcDeviceDocument.KindCylinder)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "  extend {0}  retract {1}  moving {2:0} ms  stalled {3:0} ms", stat.ExtendCount ?? 0,
                    stat.RetractCount ?? 0, stat.MovingMs ?? 0, stat.StalledMs ?? 0));
            }
            else if (kind == PlcDeviceDocument.KindVisionStation)
            {
                string yield = stat.YieldRate is double rate
                    ? string.Format(CultureInfo.InvariantCulture, "{0:0.#}%", rate * 100.0)
                    : "—";
                lines.Add(string.Format(CultureInfo.InvariantCulture,
                    "  inspections {0}  pass {1}  ng {2}  yield {3}  busy {4:0} ms", stat.Inspections ?? 0,
                    stat.PassCount ?? 0, stat.NgCount ?? 0, yield, stat.BusyMs ?? 0));
            }
            else if (kind == PlcDeviceDocument.KindConveyor)
            {
                lines.Add(string.Format(CultureInfo.InvariantCulture, "  parts {0}  running {1:0} ms",
                    stat.PartsDetected ?? 0, stat.RunningMs ?? 0));
            }
        }
        if (result.Kpis is { } kpis)
        {
            string yield = kpis.YieldRate is double rate
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.#}%", rate * 100.0)
                : "—";
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "KPI cylinders ext {0} ret {1} move {2:0} ms stall {3:0} ms", kpis.CylindersExtended,
                kpis.CylindersRetracted, kpis.CylinderMovingMs, kpis.CylinderStalledMs));
            lines.Add(string.Format(CultureInfo.InvariantCulture,
                "KPI vision    insp {0} pass {1} ng {2} yield {3} busy {4:0} ms", kpis.Inspections, kpis.Passed,
                kpis.Rejected, yield, kpis.VisionBusyMs));
            lines.Add(string.Format(CultureInfo.InvariantCulture, "KPI conveyor  parts {0} running {1:0} ms",
                kpis.PartsDetected, kpis.ConveyorRunningMs));
        }
        foreach (PlcCounterState counter in result.Counters)
        {
            lines.Add(string.Format(CultureInfo.InvariantCulture, "counter {0}  {1}/{2}  {3}", counter.Name, counter.Count,
                counter.Preset, counter.Done ? "DONE" : ""));
        }
        return lines.Count > 0 ? string.Join("\n", lines) : LocalizationService.Instance["PlcKpiEmpty"];
    }
}
