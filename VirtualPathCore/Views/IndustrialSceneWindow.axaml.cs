using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class IndustrialSceneWindow : Window
{
    private static readonly (string LabelKey, IndustrialSceneType Type)[] SceneTypes =
    {
        ("IsTypeInspection", IndustrialSceneType.InspectionLine),
        ("IsTypeBinPicking", IndustrialSceneType.BinPicking),
        ("IsTypePalletizing", IndustrialSceneType.Palletizing),
        ("IsTypeAssembly", IndustrialSceneType.Assembly),
        ("IsTypeMeasurement", IndustrialSceneType.Measurement),
        ("IsTypeSurfaceDefect", IndustrialSceneType.SurfaceDefect)
    };

    public IndustrialSceneWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        PopulateSceneTypes();
        LocalizationService.Instance.LanguageChanged += OnLanguageChanged;
        Closed += (_, _) => LocalizationService.Instance.LanguageChanged -= OnLanguageChanged;
    }

    private void OnLanguageChanged() => PopulateSceneTypes();

    private void PopulateSceneTypes()
    {
        var L = LocalizationService.Instance;
        int index = SceneTypeCombo.SelectedIndex < 0 ? 0 : SceneTypeCombo.SelectedIndex;
        SceneTypeCombo.ItemsSource = Array.ConvertAll(SceneTypes, t => L[t.LabelKey]);
        SceneTypeCombo.SelectedIndex = Math.Min(index, SceneTypes.Length - 1);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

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

    private void OnGenerate(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null) return;
        var L = LocalizationService.Instance;
        int seed = int.TryParse(SeedBox.Text, out int s) ? s : 42;
        int count = int.TryParse(CountBox.Text, out int c) ? Math.Clamp(c, 1, 20) : 8;
        int index = Math.Clamp(SceneTypeCombo.SelectedIndex, 0, SceneTypes.Length - 1);
        var options = new IndustrialSceneOptions
        {
            SceneType = SceneTypes[index].Type,
            Seed = seed,
            WorkpieceCount = count,
            IncludeDefects = DefectsCheckBox.IsChecked == true
        };
        try
        {
            vm.GenerateIndustrialScene(options);
            StatusText.Text = string.Format(L["IsGeneratedFormat"], L[SceneTypes[index].LabelKey], vm.SceneObjects.Count, seed);
        }
        catch (Exception ex)
        {
            StatusText.Text = L["IsGenerateFailed"] + ex.Message;
        }
    }

    private async void OnExportVisionPackage(object? sender, RoutedEventArgs e)
    {
        var vm = ViewModel;
        if (vm == null) return;
        try
        {
            await vm.ExportVisionPackageCommand.ExecuteAsync(null);
            StatusText.Text = vm.CameraInfo;
        }
        catch (Exception ex)
        {
            StatusText.Text = LocalizationService.Instance["IsExportFailed"] + ex.Message;
        }
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();
}
