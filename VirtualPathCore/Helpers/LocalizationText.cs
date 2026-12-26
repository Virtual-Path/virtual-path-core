using System.Globalization;
using VirtualPathCore.Services;

namespace VirtualPathCore.Helpers;

/// <summary>
/// Formats a localized resource string with an English fallback template. When the Avalonia resource
/// dictionary is not loaded (unit tests, headless tools) <see cref="LocalizationService"/> returns the key
/// itself, so the fallback keeps names and messages deterministic outside the UI.
/// </summary>
public static class LocalizationText
{
    public static string Get(string key, string fallback)
    {
        string text = LocalizationService.Instance[key];
        return string.IsNullOrEmpty(text) || text == key ? fallback : text;
    }

    public static string Format(string key, string fallback, params object?[] args)
    {
        string format = LocalizationService.Instance[key];
        if (string.IsNullOrEmpty(format) || format == key)
            format = fallback;
        return string.Format(CultureInfo.InvariantCulture, format, args);
    }
}
