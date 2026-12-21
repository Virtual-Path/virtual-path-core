using System;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VirtualPathCore.Services;

namespace VirtualPathCore.Views;

public partial class AboutWindow : Window
{
    private const string RepositoryUrl = "https://github.com/Virtual-Path/virtual-path-core";
    private const string DocsUrl = "https://github.com/Virtual-Path/virtual-path-core#readme";
    private const string ContributorsUrl = "https://github.com/Virtual-Path/virtual-path-core/blob/master/CONTRIBUTORS.md";

    public AboutWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        UpdateVersion();
        LocalizationService.Instance.LanguageChanged += UpdateVersion;
        Closed += (_, _) => LocalizationService.Instance.LanguageChanged -= UpdateVersion;
    }

    private void UpdateVersion()
    {
        VersionText.Text = string.Format(LocalizationService.Instance["AboutVersion"], AppInfo.Version);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[AboutWindow] Failed to open {url}: {ex.Message}");
        }
    }

    private void OnOpenGitHub(object? sender, RoutedEventArgs e) => OpenUrl(RepositoryUrl);

    private void OnOpenDocs(object? sender, RoutedEventArgs e) => OpenUrl(DocsUrl);

    private void OnOpenContributors(object? sender, RoutedEventArgs e) => OpenUrl(ContributorsUrl);

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}

public static class AppInfo
{
    public static string Version
    {
        get
        {
            var v = typeof(AppInfo).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        }
    }
}
