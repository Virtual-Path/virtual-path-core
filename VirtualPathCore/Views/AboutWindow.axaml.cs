using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPathCore.Services;

namespace VirtualPathCore.Views;

public partial class AboutWindow : Window
{
    public AboutWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        VersionText.Text = string.Format(LocalizationService.Instance["AboutVersion"], AppInfo.Version);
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
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            BeginMoveDrag(e);
    }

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
