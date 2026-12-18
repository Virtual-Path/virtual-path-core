using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Services;

public enum AppDialogKind
{
    Info,
    Warning,
    Error
}

public enum AppDialogResult
{
    Primary,
    Secondary,
    Cancel
}

/// <summary>Apple-style app modal sheets replacing the default message box.</summary>
public sealed class DialogService
{
    public static DialogService Instance { get; } = new();

    private static IBrush Brush(string key)
        => Application.Current?.TryFindResource(key, out var value) == true && value is IBrush brush ? brush : Brushes.Gray;

    private static Geometry? Geo(string key)
        => Application.Current?.TryFindResource(key, out var value) == true ? value as Geometry : null;

    public async Task ShowMessageAsync(string title, string message, AppDialogKind kind = AppDialogKind.Info, Window? owner = null)
    {
        await ShowAsync(title, message, kind, owner, new DialogButton(LocalizationService.Instance["DlgOk"], AppDialogResult.Primary, "primary", true));
    }

    public async Task<bool> ShowConfirmAsync(string title, string message, string primaryText, string? secondaryText = null,
        bool destructive = false, AppDialogKind kind = AppDialogKind.Warning, Window? owner = null)
    {
        var buttons = new[]
        {
            new DialogButton(LocalizationService.Instance["DlgCancel"], AppDialogResult.Cancel, "secondary", false),
            new DialogButton(primaryText, AppDialogResult.Primary, destructive ? "destructive" : "primary", true)
        };
        var result = await ShowAsync(title, message, kind, owner, buttons);
        return result == AppDialogResult.Primary;
    }

    public Task<AppDialogResult> ShowUnsavedChangesAsync(string title, string message, Window? owner = null)
    {
        var L = LocalizationService.Instance;
        return ShowAsync(title, message, AppDialogKind.Warning, owner, new[]
        {
            new DialogButton(L["DlgCancel"], AppDialogResult.Cancel, "secondary", false),
            new DialogButton(L["DlgDontSave"], AppDialogResult.Secondary, "secondary", false),
            new DialogButton(L["DlgSave"], AppDialogResult.Primary, "primary", true)
        });
    }

    private sealed record DialogButton(string Text, AppDialogResult Result, string Classes, bool IsDefault);

    private async Task<AppDialogResult> ShowAsync(string title, string message, AppDialogKind kind, Window? owner, params DialogButton[] buttons)
    {
        var result = AppDialogResult.Cancel;
        var dialog = new Window
        {
            Title = title,
            Width = 430,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent }
        };
        // Let the outer padding leave room for the soft drop shadow.
        dialog.Classes.Add("app-dialog");
        UiMotion.AttachDialogEntrance(dialog);

        var iconColorKey = kind switch
        {
            AppDialogKind.Error => "AccentRedBrush",
            AppDialogKind.Warning => "AccentOrangeBrush",
            _ => "AccentBlueBrush"
        };
        var iconGeometryKey = kind switch
        {
            AppDialogKind.Error => "IconInfo",
            AppDialogKind.Warning => "IconInfo",
            _ => "IconInfo"
        };

        var icon = new LineIcon
        {
            Data = Geo(iconGeometryKey),
            Width = 18,
            Height = 18,
            StrokeThickness = 1.8,
            Foreground = Brush(iconColorKey),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var iconBadge = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(17),
            Background = Brush(kind == AppDialogKind.Error ? "DangerSoftBrush" : kind == AppDialogKind.Warning ? "WarningSoftBrush" : "AccentSoftBrush"),
            Child = icon,
            VerticalAlignment = VerticalAlignment.Top
        };

        var titleText = new TextBlock
        {
            Text = title,
            FontSize = 15,
            FontWeight = FontWeight.SemiBold,
            Foreground = Brush("TextPrimaryBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 0, 0, 0)
        };

        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        Grid.SetColumn(iconBadge, 0);
        Grid.SetColumn(titleText, 1);
        header.Children.Add(iconBadge);
        header.Children.Add(titleText);

        var messageText = new TextBlock
        {
            Text = message,
            FontSize = 13,
            Foreground = Brush("TextSecondaryBrush"),
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 19,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var buttonPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Margin = new Thickness(0, 22, 0, 0)
        };
        Button? defaultButton = null;
        foreach (var definition in buttons)
        {
            var button = new Button
            {
                Content = definition.Text,
                Classes = { definition.Classes },
                MinWidth = 78,
                Height = 32,
                MinHeight = 32,
                IsDefault = definition.IsDefault,
                IsCancel = definition.Result == AppDialogResult.Cancel,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            var captured = definition.Result;
            button.Click += (_, _) =>
            {
                result = captured;
                dialog.Close();
            };
            buttonPanel.Children.Add(button);
            if (definition.IsDefault) defaultButton = button;
        }

        var card = new Border
        {
            Background = Brush("CardBgBrush"),
            BorderBrush = Brush("HairlineStrongBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(14),
            Padding = new Thickness(24, 22, 24, 20),
            BoxShadow = BoxShadows.Parse("0 18 46 0 #70000000"),
            Child = new StackPanel { Children = { header, messageText, buttonPanel } }
        };
        dialog.Content = new Border { Padding = new Thickness(20), Child = card };

        dialog.Opened += (_, _) => defaultButton?.Focus();

        var target = owner ?? ActiveWindow();
        if (target != null && target.IsVisible)
            await dialog.ShowDialog(target);
        else
        {
            var tcs = new TaskCompletionSource();
            dialog.Closed += (_, _) => tcs.TrySetResult();
            dialog.Show();
            await tcs.Task;
        }
        return result;
    }

    private static Window? ActiveWindow()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop)
            return null;
        return desktop.Windows.LastOrDefault(w => w.IsActive && w.IsVisible) ?? desktop.MainWindow;
    }
}
