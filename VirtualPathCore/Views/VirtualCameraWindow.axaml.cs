using System;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class VirtualCameraWindow : Window
{
    public VirtualCameraWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged()
    {
        UpdateEndpoints();
        RefreshCapture();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private string BaseUrl => string.IsNullOrWhiteSpace(BaseUrlBox.Text) ? "http://127.0.0.1:8080" : BaseUrlBox.Text!.Trim().TrimEnd('/');

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        UpdateEndpoints();
        RefreshCapture();
    }

    private void OnTitleBarPressed(object? sender, PointerPressedEventArgs e)
    {
        var current = e.Source as Control;
        while (current != null)
        {
            if (current is Button) return;
            if (current is Border && ReferenceEquals(current, sender)) break;
            current = current.Parent as Control;
        }
        if (e.ClickCount >= 2) return;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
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
