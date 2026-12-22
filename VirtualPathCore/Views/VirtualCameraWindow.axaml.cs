using System;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using VirtualPathCore.Controls;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class VirtualCameraWindow : Window
{
    private bool _lensInitialized;
    private bool _updatingLens;
    private string _sensorId = "1/1.8";

    public VirtualCameraWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        FocalBox.PropertyChanged += OnFocalBoxPropertyChanged;
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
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
        RefreshCapture();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private string BaseUrl => string.IsNullOrWhiteSpace(BaseUrlBox.Text) ? "http://127.0.0.1:8080" : BaseUrlBox.Text!.Trim().TrimEnd('/');

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        InitializeLens();
        UpdateEndpoints();
        RefreshCapture();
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
        RefreshCapture();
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

    private void RefreshCapture()
    {
        var L = LocalizationService.Instance;
        var capture = ViewModel?.CaptureFrameProvider?.Invoke();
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
        RefreshCapture();
        StatusText.Text = LocalizationService.Instance["VcRefreshed"];
    }

    private async void OnExportDepth(object? sender, RoutedEventArgs e)
    {
        if (ViewModel == null) return;
        await ViewModel.ExportDepthMapCommand.ExecuteAsync(null);
        StatusText.Text = ViewModel.CameraInfo;
    }

    private async void OnExportIntrinsics(object? sender, RoutedEventArgs e)
    {
        if (ViewModel == null) return;
        await ViewModel.ExportCameraIntrinsicsCommand.ExecuteAsync(null);
        StatusText.Text = ViewModel.CameraInfo;
    }

    private async void OnCopyEndpoints(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        await clipboard.SetTextAsync(EndpointsText.Text ?? "");
        StatusText.Text = LocalizationService.Instance["VcEndpointsCopied"];
    }

    private async void OnCopyRunCommand(object? sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null) return;
        await clipboard.SetTextAsync("dotnet run --project VirtualPathCore.CameraBridge -- --serve --port 8080");
        StatusText.Text = LocalizationService.Instance["VcRunCopied"];
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
