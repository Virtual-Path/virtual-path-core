using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

/// <summary>
/// Code-behind for the CAD import wizard window. The view model is UI-free (<see cref="CadImportViewModel"/>);
/// this class only attaches visual entrance motion, closes on "Finish" and hands "Open placeholder alignment"
/// over to the main view model (which closes this dialog and opens the alignment dialog).
/// </summary>
public partial class CadImportWindow : Window
{
    private CadImportViewModel? _vm;

    public CadImportWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        DataContextChanged += (_, _) => Attach(DataContext as CadImportViewModel);
        Closed += (_, _) => Attach(null);
    }

    private void Attach(CadImportViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null)
        {
            _vm.OpenAlignmentRequested -= OnOpenAlignment;
            _vm.FinishedRequested -= OnFinished;
        }
        _vm = vm;
        if (_vm != null)
        {
            _vm.OpenAlignmentRequested += OnOpenAlignment;
            _vm.FinishedRequested += OnFinished;
        }
    }

    private void OnFinished() => Close();

    private void OnOpenAlignment(CadImportResult result, string lineId)
    {
        MainViewModel? main = Owner?.DataContext as MainViewModel;
        if (main == null && Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            main = desktop.MainWindow?.DataContext as MainViewModel;
        Close();
        if (main != null)
        {
            // Fire-and-forget dialog open: route through SafeUiAction so a failure cannot surface as an
            // unobserved task exception (the dialog itself reports user-facing errors).
            SafeUiAction.Run(() => main.ShowCadAlignmentAsync(result, string.IsNullOrEmpty(lineId) ? null : lineId), ex =>
                System.Diagnostics.Debug.WriteLine($"[CadImportWindow] Opening alignment dialog failed: {ex}"));
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
