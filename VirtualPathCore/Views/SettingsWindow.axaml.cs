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
    private static readonly int[] AutoSaveOptions = { 0, 30, 60, 300 };
    private static readonly string[] ThemeKeys = { "StThemeSystem", "StThemeDark", "StThemeLight" };
    private static readonly string[] ThemeValues = { "System", "Dark", "Light" };
    private static readonly string[] AutoSaveKeys = { "StAutoSaveOff", "StAutoSave30", "StAutoSave60", "StAutoSave300" };

    public SettingsWindow()
    {
        InitializeComponent();
        UiMotion.AttachDialogEntrance(this);
        PopulateOptions();
    }

    private void PopulateOptions()
    {
        var L = LocalizationService.Instance;

        LanguageCombo.ItemsSource = new[] { L["StLanguageEnglish"], L["StLanguageChinese"] };
        LanguageCombo.SelectedIndex = L.IsChinese ? 1 : 0;

        ThemeCombo.ItemsSource = new[] { L["StThemeSystem"], L["StThemeDark"], L["StThemeLight"] };
        string theme = App.SettingsService.GetTheme();
        int themeIndex = Array.IndexOf(ThemeValues, theme);
        ThemeCombo.SelectedIndex = themeIndex >= 0 ? themeIndex : 0;

        MsaaCombo.ItemsSource = Array.ConvertAll(MsaaOptions, v => v.ToString());
        int msaa = App.SettingsService.GetMsaaSamples();
        int index = Array.IndexOf(MsaaOptions, msaa);
        MsaaCombo.SelectedIndex = index >= 0 ? index : 2;

        ShowGridCheckBox.IsChecked = App.SettingsService.GetShowGrid();
        ShowStatsCheckBox.IsChecked = App.SettingsService.GetShowRenderStats();

        FovBox.Value = App.SettingsService.GetDefaultFov();

        UnitCombo.ItemsSource = new[] { L["StUnitMm"], L["StUnitM"] };
        UnitCombo.SelectedIndex = App.SettingsService.GetLengthUnit() == "m" ? 1 : 0;

        AutoSaveCombo.ItemsSource = Array.ConvertAll(AutoSaveKeys, k => L[k]);
        int autoSave = App.SettingsService.GetAutoSaveSeconds();
        int autoIndex = Array.IndexOf(AutoSaveOptions, autoSave);
        AutoSaveCombo.SelectedIndex = autoIndex >= 0 ? autoIndex : 0;

        SettingsPathText.Text = App.SettingsService.SettingsFilePath;
        FooterStatus.IsVisible = false;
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
        string theme = ThemeValues[Math.Clamp(ThemeCombo.SelectedIndex, 0, ThemeValues.Length - 1)];
        int msaa = MsaaCombo.SelectedIndex >= 0 ? MsaaOptions[Math.Min(MsaaCombo.SelectedIndex, MsaaOptions.Length - 1)] : 4;
        bool showGrid = ShowGridCheckBox.IsChecked == true;
        bool showStats = ShowStatsCheckBox.IsChecked == true;
        int autoSave = AutoSaveOptions[Math.Clamp(AutoSaveCombo.SelectedIndex, 0, AutoSaveOptions.Length - 1)];
        string unit = UnitCombo.SelectedIndex == 1 ? UnitService.Meters : UnitService.Millimeters;
        FovBox.CommitEdit();
        float fov = SettingsService.ClampFov(FovBox.Value);

        App.SettingsService.SaveGeneral(language, msaa, showGrid, theme, autoSave, fov, showStats, unit);
        UnitService.SetUnit(unit);
        LocalizationService.Instance.SetLanguage(language, persist: false);
        ThemeService.Instance.SetTheme(theme, persist: false);
        ApplyToViewModel(msaa, showGrid, fov, showStats);
        Close();
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        App.SettingsService.ResetAll();
        UnitService.SetUnit(App.SettingsService.GetLengthUnit());
        LocalizationService.Instance.SetLanguage("en-US", persist: false);
        ThemeService.Instance.SetTheme("System", persist: false);
        ApplyToViewModel(App.SettingsService.GetMsaaSamples(), App.SettingsService.GetShowGrid(), App.SettingsService.GetDefaultFov(), App.SettingsService.GetShowRenderStats());
        PopulateOptions();
        if (DataContext is MainViewModel vm)
            vm.AutoSaveSeconds = App.SettingsService.GetAutoSaveSeconds();
        FooterStatus.Text = LocalizationService.Instance["StResetDone"];
        FooterStatus.IsVisible = true;
    }

    private static void ApplyToViewModel(int msaa, bool showGrid, float fov, bool showStats)
    {
        if (CurrentMainViewModel() is { } vm)
        {
            vm.MsaaSamples = msaa;
            vm.ShowGrid = showGrid;
            vm.DefaultFov = fov;
            vm.ShowRenderStats = showStats;
        }
    }

    private static MainViewModel? CurrentMainViewModel()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            return desktop.MainWindow?.DataContext as MainViewModel;
        return null;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close();
}
