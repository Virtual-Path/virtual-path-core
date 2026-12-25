using System;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

/// <summary>
/// Code-behind for the M8 placeholder alignment dialog. All matching, editing and apply logic lives in
/// the UI-free <see cref="CadAlignmentViewModel"/>; this class closes the dialog after a successful apply.
/// </summary>
public partial class CadAlignmentWindow : Window
{
    private CadAlignmentViewModel? _vm;

    public CadAlignmentWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        DataContextChanged += (_, _) => Attach(DataContext as CadAlignmentViewModel);
        Closed += (_, _) => Attach(null);
    }

    private void Attach(CadAlignmentViewModel? vm)
    {
        if (ReferenceEquals(_vm, vm)) return;
        if (_vm != null)
            _vm.Applied -= OnApplied;
        _vm = vm;
        if (_vm != null)
            _vm.Applied += OnApplied;
    }

    private void OnApplied(CadAlignmentApplyResult result)
    {
        if (result.Applied)
            Close();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
