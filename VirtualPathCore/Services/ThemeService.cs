using System;
using Avalonia;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Platform;
using Avalonia.Styling;

namespace VirtualPathCore.Services;

/// <summary>Swaps the light/dark theme dictionaries and Fluent theme variant at runtime.</summary>
public sealed class ThemeService
{
    public static ThemeService Instance { get; } = new();

    private string _requested = "System";

    public string RequestedTheme => _requested;
    public bool IsDark { get; private set; } = true;
    public event Action? ThemeChanged;

    public void InitializeFromSettings()
    {
        string theme = Normalize(App.SettingsService?.GetTheme());
        bool dark = ResolveIsDark(theme);
        ApplyDictionary(dark);
        _requested = theme;
        IsDark = dark;
        ApplyVariant(dark);
    }

    public void SetTheme(string? theme, bool persist = true)
    {
        string normalized = Normalize(theme);
        bool dark = ResolveIsDark(normalized);
        bool changed = normalized != _requested || dark != IsDark;
        _requested = normalized;
        IsDark = dark;
        ApplyDictionary(dark);
        ApplyVariant(dark);
        if (persist) App.SettingsService?.SetTheme(normalized);
        if (changed) ThemeChanged?.Invoke();
    }

    private static string Normalize(string? theme)
    {
        if (string.Equals(theme, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
        if (string.Equals(theme, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
        return "System";
    }

    private static bool ResolveIsDark(string theme)
    {
        if (theme == "Light") return false;
        if (theme == "Dark") return true;
        try
        {
            var settings = Application.Current?.PlatformSettings;
            if (settings != null)
                return settings.GetColorValues().ThemeVariant != PlatformThemeVariant.Light;
        }
        catch
        {
            // Ignore platform settings failures and keep the dark default.
        }
        return true;
    }

    private static void ApplyVariant(bool dark)
    {
        var app = Application.Current;
        if (app == null) return;
        try
        {
            app.RequestedThemeVariant = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        }
        catch
        {
            // Design-time hosts may not support theme variants.
        }
    }

    private static void ApplyDictionary(bool dark)
    {
        var app = Application.Current;
        if (app == null) return;
        var dictionaries = app.Resources.MergedDictionaries;
        int existing = -1;
        for (int i = 0; i < dictionaries.Count; i++)
        {
            if (dictionaries[i] is ResourceInclude include && include.Source != null &&
                include.Source.OriginalString.Contains("/Resources/Themes/", StringComparison.OrdinalIgnoreCase) &&
                include.Source.OriginalString.EndsWith("Theme.axaml", StringComparison.OrdinalIgnoreCase))
            {
                existing = i;
                break;
            }
        }

        ResourceInclude replacement;
        try
        {
            replacement = new ResourceInclude(new Uri("avares://VirtualPathCore/"))
            {
                Source = new Uri($"avares://VirtualPathCore/Resources/Themes/{(dark ? "DarkTheme" : "LightTheme")}.axaml", UriKind.Absolute)
            };
        }
        catch
        {
            return;
        }

        if (existing >= 0)
            dictionaries[existing] = replacement;
        else
            dictionaries.Add(replacement);
    }
}
