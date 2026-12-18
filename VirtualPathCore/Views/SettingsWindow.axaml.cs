using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class SettingsWindow : Window
{
    private static readonly int[] MsaaOptions = { 1, 2, 4, 8, 16 };

    public SettingsWindow()
    {
        InitializeComponent();
        var L = LocalizationService.Instance;
        LanguageCombo.ItemsSource = new[] { L["StLanguageEnglish"], L["StLanguageChinese"] };
        LanguageCombo.SelectedIndex = L.IsChinese ? 1 : 0;
        MsaaCombo.ItemsSource = Array.ConvertAll(MsaaOptions, v => v.ToString());
        int msaa = App.SettingsService.GetMsaaSamples();
        int index = Array.IndexOf(MsaaOptions, msaa);
        MsaaCombo.SelectedIndex = index >= 0 ? index : 2;
        ShowGridCheckBox.IsChecked = App.SettingsService.GetShowGrid();
        SettingsPathText.Text = App.SettingsService.SettingsFilePath;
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

    private void OnSave(object? sender, RoutedEventArgs e)
    {
        string language = LanguageCombo.SelectedIndex == 1 ? "zh-CN" : "en-US";
        int msaa = MsaaCombo.SelectedIndex >= 0 ? MsaaOptions[Math.Min(MsaaCombo.SelectedIndex, MsaaOptions.Length - 1)] : 4;
        bool showGrid = ShowGridCheckBox.IsChecked == true;
        App.SettingsService.SaveGeneral(language, msaa, showGrid);
        LocalizationService.Instance.SetLanguage(language, persist: false);
        if (DataContext is MainViewModel vm)
        {
            vm.MsaaSamples = msaa;
            vm.ShowGrid = showGrid;
        }
        Close();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
