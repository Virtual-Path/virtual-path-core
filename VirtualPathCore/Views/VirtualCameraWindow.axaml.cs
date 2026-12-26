using System;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using VirtualPathCore.Controls;
using VirtualPathCore.Helpers;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class VirtualCameraWindow : Window
{
    private bool _lensInitialized;
    private bool _updatingLens;
    private string _sensorId = "1/1.8";
    private bool _closed;
    // Incremented for every capture refresh; an older async capture that completes late is dropped.
    private int _captureVersion;

    public VirtualCameraWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        FocalBox.PropertyChanged += OnFocalBoxPropertyChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Closed += OnWindowClosed;
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _closed = true;
        _captureVersion++;
        LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
        FocalBox.PropertyChanged -= OnFocalBoxPropertyChanged;
    }

    private void OnLanguageChanged()
    {
        if (_lensInitialized)
        {
            _updatingLens = true;
            try
            {
                PopulateSensors();
            }
            finally
            {
                _updatingLens = false;
            }
            UpdateLensPreview();
        }
        UpdateEndpoints();
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private string BaseUrl => string.IsNullOrWhiteSpace(BaseUrlBox.Text) ? "http://127.0.0.1:8080" : BaseUrlBox.Text!.Trim().TrimEnd('/');

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        InitializeLens();
        UpdateEndpoints();
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
    }

    private void InitializeLens()
    {
        _updatingLens = true;
        try
        {
            _sensorId = App.SettingsService.GetLensSensor();
            PopulateSensors();
            var sensor = SelectedSensor();
            float fov = ViewModel?.DefaultFov ?? App.SettingsService.GetDefaultFov();
            float focal = LensSpec.FocalLengthForVerticalFov(fov, sensor.HeightMm);
            FocalBox.Value = MathF.Round(Math.Clamp(focal, 1f, 500f), 1);
            _lensInitialized = true;
        }
        finally
        {
            _updatingLens = false;
        }
        UpdateLensPreview();
    }

    private void PopulateSensors()
    {
        var L = LocalizationService.Instance;
        var sensors = LensPresets.Sensors;
        SensorCombo.ItemsSource = sensors
            .Select(s => $"{L[s.LabelKey]}  ({s.WidthMm:0.#} × {s.HeightMm:0.#} mm)")
            .ToList();
        int index = 0;
        for (int i = 0; i < sensors.Count; i++)
        {
            if (string.Equals(sensors[i].Id, _sensorId, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }
        SensorCombo.SelectedIndex = index;
        _sensorId = sensors[index].Id;
    }

    private SensorPreset SelectedSensor()
    {
        int index = Math.Clamp(SensorCombo.SelectedIndex, 0, LensPresets.Sensors.Count - 1);
        return LensPresets.Sensors[index];
    }

    private void OnFocalBoxPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property != NumericBox.ValueProperty) return;
        if (!_lensInitialized || _updatingLens) return;
        UpdateLensPreview();
    }

    private void OnSensorChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_lensInitialized || _updatingLens) return;
        _sensorId = SelectedSensor().Id;
        UpdateLensPreview();
    }

    private void UpdateLensPreview()
    {
        if (!_lensInitialized) return;
        var sensor = SelectedSensor();
        var spec = new LensSpec(Math.Clamp(FocalBox.Value, 1f, 500f), sensor.WidthMm, sensor.HeightMm).Clamp();
        var L = LocalizationService.Instance;
        LensFovText.Text = string.Format(L["VcLensFov"], spec.HorizontalFovDegrees, spec.VerticalFovDegrees, spec.DiagonalFovDegrees);
        float clamped = SettingsService.ClampFov(spec.VerticalFovDegrees);
        LensHintText.Text = MathF.Abs(clamped - spec.VerticalFovDegrees) > 0.05f
            ? string.Format(L["VcLensClampHint"], SettingsService.MinFov, SettingsService.MaxFov, clamped)
            : L["VcLensHint"];
    }

    private void OnApplyLens(object? sender, RoutedEventArgs e)
    {
        FocalBox.CommitEdit();
        var sensor = SelectedSensor();
        var spec = new LensSpec(FocalBox.Value, sensor.WidthMm, sensor.HeightMm).Clamp();
        float fov = SettingsService.ClampFov(spec.VerticalFovDegrees);
        if (ViewModel is { } vm)
            vm.DefaultFov = fov;
        App.SettingsService.SetLens(spec.FocalLengthMm, sensor.Id);
        _sensorId = sensor.Id;
        UpdateLensPreview();
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
        StatusText.Text = string.Format(LocalizationService.Instance["VcLensApplied"], fov, spec.FocalLengthMm);
    }

    private void OnBaseUrlChanged(object? sender, TextChangedEventArgs e) => UpdateEndpoints();

    private void UpdateEndpoints()
    {
        var L = LocalizationService.Instance;
        string b = BaseUrl;
        EndpointsText.Text =
            $"{L["VcEpMjpeg"]} : {b}/cam1\n" +
            $"{L["VcEpDepth"]} : {b}/cam1/depth\n" +
            $"{L["VcEpRgb"]} : {b}/cam1/rgb\n" +
            $"{L["VcEpIntrinsics"]} : {b}/cam1/intrinsics";
    }

    /// <summary>
    /// Refresh the capture summary. The provider marshals the GL read-back to the render thread and completes
    /// asynchronously; a version counter drops results of superseded refreshes and the window's closed state
    /// stops late continuations from touching the controls.
    /// </summary>
    private async Task RefreshCaptureAsync()
    {
        int version = ++_captureVersion;
        var provider = ViewModel?.CaptureFrameProvider;
        CameraCapture? capture = null;
        if (provider != null)
        {
            try
            {
                capture = await provider();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"[VirtualCameraWindow] Viewport capture failed: {ex.Message}");
                capture = null;
            }
        }
        if (_closed || version != _captureVersion)
            return;

        var L = LocalizationService.Instance;
        if (capture == null)
        {
            CaptureSummaryText.Text = L["VcNotReady"];
            IntrinsicsPreview.Text = "";
            ExportDepthButton.IsEnabled = false;
            ExportIntrinsicsButton.IsEnabled = false;
            return;
        }
        ExportDepthButton.IsEnabled = true;
        ExportIntrinsicsButton.IsEnabled = true;
        try
        {
            using var doc = JsonDocument.Parse(capture.IntrinsicsJson);
            var r = doc.RootElement;
            CaptureSummaryText.Text =
                $"{L["VcResolution"]} {capture.Width}x{capture.Height}  |  fx={r.GetProperty("fx").GetDouble():F2}  fy={r.GetProperty("fy").GetDouble():F2}  " +
                $"cx={r.GetProperty("cx").GetDouble():F1}  cy={r.GetProperty("cy").GetDouble():F1}  |  near={capture.Near:F2}  far={capture.Far:F2}  |  mm";
            IntrinsicsPreview.Text = JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
        }
        catch (Exception ex)
        {
            CaptureSummaryText.Text = L["VcParseError"] + ex.Message;
            IntrinsicsPreview.Text = capture.IntrinsicsJson;
        }
    }

    private void OnRefresh(object? sender, RoutedEventArgs e)
    {
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
        StatusText.Text = LocalizationService.Instance["VcRefreshed"];
    }

    // Async UI actions go through SafeUiAction so an unexpected failure (export, clipboard lock) is surfaced
    // in the status line instead of escaping an async void handler and terminating the process.
    private void OnExportDepth(object? sender, RoutedEventArgs e) => SafeUiAction.Run(ExportDepthAsync, OnActionError);

    private async Task ExportDepthAsync()
    {
        if (ViewModel is not { } vm) return;
        await vm.ExportDepthMapCommand.ExecuteAsync(null);
        if (!_closed) StatusText.Text = vm.CameraInfo;
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
    }

    private void OnExportIntrinsics(object? sender, RoutedEventArgs e) => SafeUiAction.Run(ExportIntrinsicsAsync, OnActionError);

    private async Task ExportIntrinsicsAsync()
    {
        if (ViewModel is not { } vm) return;
        await vm.ExportCameraIntrinsicsCommand.ExecuteAsync(null);
        if (!_closed) StatusText.Text = vm.CameraInfo;
        SafeUiAction.Run(RefreshCaptureAsync, OnActionError);
    }

    private void OnCopyEndpoints(object? sender, RoutedEventArgs e)
        => SafeUiAction.Run(() => CopyToClipboardAsync(EndpointsText.Text ?? "", LocalizationService.Instance["VcEndpointsCopied"]), OnActionError);

    private void OnCopyRunCommand(object? sender, RoutedEventArgs e)
        => SafeUiAction.Run(() => CopyToClipboardAsync("dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080", LocalizationService.Instance["VcRunCopied"]), OnActionError);

    private async Task CopyToClipboardAsync(string text, string copiedStatus)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        await clipboard.SetTextAsync(text);
        if (!_closed) StatusText.Text = copiedStatus;
    }

    private void OnActionError(Exception ex)
    {
        if (_closed) return;
        StatusText.Text = LocalizationService.Instance["ErrUnexpected"] + ": " + ex.Message;
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
