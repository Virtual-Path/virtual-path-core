using System;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;

namespace VirtualPathCore.Services;

/// <summary>Runtime localization: swaps the application's string resource dictionary and updates UI bindings via DynamicResource.</summary>
public sealed class LocalizationService
{
    public static LocalizationService Instance { get; } = new();

    private string _language = "en-US";

    public string CurrentLanguage => _language;
    public bool IsChinese => _language.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    public event Action? LanguageChanged;

    public string this[string key] => Get(key);

    public string Get(string key)
    {
        if (Application.Current?.TryFindResource(key, out var value) == true && value is string text)
            return text;
        return key;
    }

    public void InitializeFromSettings()
    {
        string lang = Normalize(App.SettingsService?.GetLanguage());
        Apply(lang);
        _language = lang;
        LanguageChanged?.Invoke();
    }

    public void SetLanguage(string? language, bool persist = true)
    {
        string normalized = Normalize(language);
        bool changed = !string.Equals(normalized, _language, StringComparison.OrdinalIgnoreCase);
        Apply(normalized);
        _language = normalized;
        if (persist) App.SettingsService?.SetLanguage(normalized);
        if (changed) LanguageChanged?.Invoke();
    }

    private static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return "en-US";
        return language.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-CN" : "en-US";
    }

    private static void Apply(string language)
    {
        var culture = new CultureInfo(language == "zh-CN" ? "zh-CN" : "en-US");
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.CurrentCulture = culture;

        var app = Application.Current;
        if (app == null) return;
        var dictionaries = app.Resources.MergedDictionaries;
        string resourceLanguage = language == "zh-CN" ? "zh-CN" : "en";
        ResourceInclude? include;
        try
        {
            include = new ResourceInclude(new Uri("avares://VirtualPathCore/"))
            {
                Source = new Uri($"avares://VirtualPathCore/Resources/Localization/Strings.{resourceLanguage}.axaml", UriKind.Absolute)
            };
        }
        catch
        {
            return;
        }
        int existing = -1;
        for (int i = 0; i < dictionaries.Count; i++)
        {
            if (dictionaries[i] is ResourceInclude current && current.Source != null &&
                current.Source.OriginalString.Contains("/Localization/Strings.", StringComparison.OrdinalIgnoreCase))
            {
                existing = i;
                break;
            }
        }
        if (existing >= 0)
            dictionaries[existing] = include;
        else
            dictionaries.Add(include);
    }
}
