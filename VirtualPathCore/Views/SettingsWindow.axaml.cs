using System;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using VirtualPathCore.Services;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Views;

public partial class SettingsWindow : Window
{
    private static readonly int[] MsaaOptions = { 1, 2, 4, 8, 16 };
    private static readonly int[] AutoSaveOptions = { 0, 30, 60, 300 };
    private static readonly string[] ThemeValues = { "System", "Dark", "Light" };
    private static readonly string[] AutoSaveKeys = { "StAutoSaveOff", "StAutoSave30", "StAutoSave60", "StAutoSave300" };
    private static readonly string[] PresetKeys =
    {
        "StPresetPerformance", "StPresetBalanced", "StPresetHigh", "StPresetUltra", "StPresetCustom"
    };
    private static readonly string[] ShadowKeys =
    {
        "StShadowOff", "StShadowLow", "StShadowMedium", "StShadowHigh"
    };

    private bool _updatingGraphics;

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

        // Graphics & performance
        _updatingGraphics = true;
        try
        {
            GraphicsPresetCombo.ItemsSource = Array.ConvertAll(PresetKeys, k => L[k]);
            RenderScaleCombo.ItemsSource = GraphicsQuality.RenderScaleOptions.Select(GraphicsQuality.RenderScaleLabel).ToArray();
            MsaaCombo.ItemsSource = Array.ConvertAll(MsaaOptions, v => v.ToString());
            ShadowCombo.ItemsSource = Array.ConvertAll(ShadowKeys, k => L[k]);

            float renderScale = App.SettingsService.GetRenderScale();
            int scaleIndex = FindRenderScaleIndex(renderScale);
            RenderScaleCombo.SelectedIndex = scaleIndex;

            int msaa = App.SettingsService.GetMsaaSamples();
            int msaaIndex = Array.IndexOf(MsaaOptions, msaa);
            MsaaCombo.SelectedIndex = msaaIndex >= 0 ? msaaIndex : 2;

            string shadow = App.SettingsService.GetShadowQuality();
            int shadowIndex = Array.IndexOf(GraphicsQuality.ShadowQualityNames, shadow);
            ShadowCombo.SelectedIndex = shadowIndex >= 0 ? shadowIndex : 2;

            PostProcessingCheckBox.IsChecked = App.SettingsService.GetPostProcessing();
            ProceduralDetailCheckBox.IsChecked = App.SettingsService.GetProceduralDetail();
            ShowStatsCheckBox.IsChecked = App.SettingsService.GetShowRenderStats();

            string preset = GraphicsQuality.DetectPreset(renderScale, msaa, shadow,
                App.SettingsService.GetPostProcessing(), App.SettingsService.GetProceduralDetail());
            int presetIndex = Array.IndexOf(GraphicsQuality.PresetNames, preset);
            GraphicsPresetCombo.SelectedIndex = presetIndex >= 0 ? presetIndex : 2;
        }
        finally
        {
            _updatingGraphics = false;
        }

        ShowGridCheckBox.IsChecked = App.SettingsService.GetShowGrid();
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

    private static int FindRenderScaleIndex(float scale)
    {
        int best = 2; // 100%
        float bestDelta = float.MaxValue;
        for (int i = 0; i < GraphicsQuality.RenderScaleOptions.Length; i++)
        {
            float delta = MathF.Abs(GraphicsQuality.RenderScaleOptions[i] - scale);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = i;
            }
        }
        return best;
    }

    private void OnGraphicsPresetChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingGraphics || GraphicsPresetCombo.SelectedIndex < 0)
            return;

        string preset = GraphicsQuality.PresetNames[Math.Clamp(GraphicsPresetCombo.SelectedIndex, 0, GraphicsQuality.PresetNames.Length - 1)];
        if (preset == "Custom")
            return;

        var values = GraphicsQuality.ForPreset(preset);
        _updatingGraphics = true;
        try
        {
            RenderScaleCombo.SelectedIndex = FindRenderScaleIndex(values.RenderScale);
            int msaaIndex = Array.IndexOf(MsaaOptions, values.MsaaSamples);
            MsaaCombo.SelectedIndex = msaaIndex >= 0 ? msaaIndex : 2;
            int shadowIndex = Array.IndexOf(GraphicsQuality.ShadowQualityNames, values.ShadowQuality);
            ShadowCombo.SelectedIndex = shadowIndex >= 0 ? shadowIndex : 2;
            PostProcessingCheckBox.IsChecked = values.PostProcessing;
            ProceduralDetailCheckBox.IsChecked = values.ProceduralDetail;
        }
        finally
        {
            _updatingGraphics = false;
        }
    }

    private void OnGraphicsOptionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingGraphics) return;
        UpdateDetectedPreset();
    }

    private void OnGraphicsCheckChanged(object? sender, RoutedEventArgs e)
    {
        if (_updatingGraphics) return;
        UpdateDetectedPreset();
    }

    private void UpdateDetectedPreset()
    {
        _updatingGraphics = true;
        try
        {
            int scaleIndex = Math.Clamp(RenderScaleCombo.SelectedIndex, 0, GraphicsQuality.RenderScaleOptions.Length - 1);
            float scale = GraphicsQuality.RenderScaleOptions[scaleIndex];
            int msaa = MsaaOptions[Math.Clamp(MsaaCombo.SelectedIndex, 0, MsaaOptions.Length - 1)];
            string shadow = GraphicsQuality.ShadowQualityNames[Math.Clamp(ShadowCombo.SelectedIndex, 0, GraphicsQuality.ShadowQualityNames.Length - 1)];
            bool post = PostProcessingCheckBox.IsChecked == true;
            bool detail = ProceduralDetailCheckBox.IsChecked == true;
            string preset = GraphicsQuality.DetectPreset(scale, msaa, shadow, post, detail);
            int presetIndex = Array.IndexOf(GraphicsQuality.PresetNames, preset);
            GraphicsPresetCombo.SelectedIndex = presetIndex >= 0 ? presetIndex : GraphicsQuality.PresetNames.Length - 1;
        }
        finally
        {
            _updatingGraphics = false;
        }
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

        float renderScale = GraphicsQuality.RenderScaleOptions[
            Math.Clamp(RenderScaleCombo.SelectedIndex, 0, GraphicsQuality.RenderScaleOptions.Length - 1)];
        string shadow = GraphicsQuality.ShadowQualityNames[
            Math.Clamp(ShadowCombo.SelectedIndex, 0, GraphicsQuality.ShadowQualityNames.Length - 1)];
        bool post = PostProcessingCheckBox.IsChecked == true;
        bool detail = ProceduralDetailCheckBox.IsChecked == true;
        string preset = GraphicsQuality.DetectPreset(renderScale, msaa, shadow, post, detail);

        App.SettingsService.SaveGeneral(language, msaa, showGrid, theme, autoSave, fov, showStats, unit,
            renderScale, shadow, post, detail, preset);
        UnitService.SetUnit(unit);
        LocalizationService.Instance.SetLanguage(language, persist: false);
        ThemeService.Instance.SetTheme(theme, persist: false);
        ApplyToViewModel(msaa, showGrid, fov, showStats, renderScale, shadow, post, detail);
        Close();
    }

    private void OnReset(object? sender, RoutedEventArgs e)
    {
        App.SettingsService.ResetAll();
        UnitService.SetUnit(App.SettingsService.GetLengthUnit());
        LocalizationService.Instance.SetLanguage("en-US", persist: false);
        ThemeService.Instance.SetTheme("System", persist: false);
        ApplyToViewModel(App.SettingsService.GetMsaaSamples(), App.SettingsService.GetShowGrid(),
            App.SettingsService.GetDefaultFov(), App.SettingsService.GetShowRenderStats(),
            App.SettingsService.GetRenderScale(), App.SettingsService.GetShadowQuality(),
            App.SettingsService.GetPostProcessing(), App.SettingsService.GetProceduralDetail());
        PopulateOptions();
        if (DataContext is MainViewModel vm)
            vm.AutoSaveSeconds = App.SettingsService.GetAutoSaveSeconds();
        FooterStatus.Text = LocalizationService.Instance["StResetDone"];
        FooterStatus.IsVisible = true;
    }

    private static void ApplyToViewModel(int msaa, bool showGrid, float fov, bool showStats,
        float renderScale, string shadowQuality, bool postProcessing, bool proceduralDetail)
    {
        if (CurrentMainViewModel() is { } vm)
        {
            vm.MsaaSamples = msaa;
            vm.ShowGrid = showGrid;
            vm.DefaultFov = fov;
            vm.ShowRenderStats = showStats;
            vm.RenderScale = renderScale;
            vm.ShadowQuality = shadowQuality;
            vm.PostProcessingEnabled = postProcessing;
            vm.ProceduralDetailEnabled = proceduralDetail;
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
