using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace VirtualPathCore.Views.Components;

/// <summary>
/// Shared custom title bar for tool dialogs: app logo badge, centred title, close button and
/// drag-to-move.
/// </summary>
public partial class DialogTitleBar : UserControl
{
    public static readonly StyledProperty<string?> TitleProperty =
        AvaloniaProperty.Register<DialogTitleBar, string?>(nameof(Title));

    public DialogTitleBar()
    {
        InitializeComponent();
    }

    public string? Title
    {
        get => GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    /// <summary>Raised just before the owning window is closed by the title-bar button.</summary>
    public event EventHandler? CloseRequested;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TitleProperty && TitleText != null)
            TitleText.Text = Title ?? "";
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            return;

        var current = e.Source as Control;
        while (current != null)
        {
            if (current is Button)
                return;
            if (ReferenceEquals(current, sender))
                break;
            current = current.Parent as Control;
        }

        if (TopLevel.GetTopLevel(this) is Window window)
            window.BeginMoveDrag(e);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CloseRequested?.Invoke(this, EventArgs.Empty);
        if (TopLevel.GetTopLevel(this) is Window window)
            window.Close();
    }
}
