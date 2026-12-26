using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace VirtualPathCore.Tests;

/// <summary>
/// Audits the Dark and Light theme palettes for WCAG 2.1 contrast:
/// body text ≥ 4.5:1, accent text/icons ≥ 4.5:1 and white text on filled
/// accent / danger buttons ≥ 4.5:1.
/// </summary>
public class ThemeContrastTests
{
    private const string XKey = "{http://schemas.microsoft.com/winfx/2006/xaml}Key";

    private sealed class Palette
    {
        public Dictionary<string, string> Colors { get; } = new(StringComparer.Ordinal);
        public Dictionary<string, string> Brushes { get; } = new(StringComparer.Ordinal);

        public string Brush(string key) => Brushes.TryGetValue(key, out var hex)
            ? hex
            : throw new InvalidOperationException($"Brush '{key}' not found in theme.");
    }

    private static string ThemePath(string themeName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            var candidate = Path.Combine(dir.FullName, "VirtualPathCore", "Resources", "Themes", $"{themeName}.axaml");
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }
        throw new FileNotFoundException($"Could not locate {themeName}.axaml from {AppContext.BaseDirectory}");
    }

    private static Palette Load(string themeName)
    {
        var doc = XDocument.Load(ThemePath(themeName));
        var palette = new Palette();
        foreach (var color in doc.Descendants().Where(e => e.Name.LocalName == "Color"))
        {
            var key = color.Attribute(XKey)?.Value;
            if (key != null) palette.Colors[key] = Normalize(color.Value);
        }
        foreach (var brush in doc.Descendants().Where(e => e.Name.LocalName == "SolidColorBrush"))
        {
            var key = brush.Attribute(XKey)?.Value;
            var value = brush.Attribute("Color")?.Value;
            if (key == null || value == null) continue;
            if (value.StartsWith("{StaticResource ", StringComparison.Ordinal))
            {
                var refKey = value.Substring("{StaticResource ".Length).TrimEnd('}').Trim();
                if (palette.Colors.TryGetValue(refKey, out var resolved)) palette.Brushes[key] = resolved;
            }
            else
            {
                palette.Brushes[key] = Normalize(value);
            }
        }
        return palette;
    }

    private static string Normalize(string hex)
    {
        hex = hex.Trim().TrimStart('#');
        if (hex.Length == 8) hex = hex.Substring(2); // strip alpha
        return "#" + hex.ToUpperInvariant();
    }

    private static double Channel(byte value)
    {
        double c = value / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(string hex)
    {
        hex = Normalize(hex);
        byte r = byte.Parse(hex.Substring(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte g = byte.Parse(hex.Substring(3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        byte b = byte.Parse(hex.Substring(5, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    public static double Contrast(string first, string second)
    {
        double l1 = Luminance(first), l2 = Luminance(second);
        double hi = Math.Max(l1, l2), lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static IEnumerable<object[]> ThemeNames => new[] { new object[] { "DarkTheme" }, new object[] { "LightTheme" } };

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_DefinesAccessibleAccentAndFocusBrushes(string themeName)
    {
        var palette = Load(themeName);
        foreach (var key in new[]
                 {
                     "AccentButtonBrush", "AccentButtonHoverBrush", "AccentButtonPressedBrush",
                     "DangerButtonBrush", "DangerButtonHoverBrush", "DangerButtonPressedBrush", "FocusRingBrush"
                 })
        {
            Assert.True(palette.Brushes.ContainsKey(key), $"{themeName} is missing {key}");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_TextBrushesMeetContrastOnEverySurface(string themeName)
    {
        var palette = Load(themeName);
        var surfaces = new[] { "WindowBgBrush", "SidebarBgBrush", "PanelBgBrush", "CardBgBrush", "InputBgBrush", "ToolbarBgBrush", "ToolbarGroupBrush" };
        foreach (var textKey in new[] { "TextPrimaryBrush", "TextSecondaryBrush", "TextTertiaryBrush" })
        {
            foreach (var surface in surfaces)
            {
                double ratio = Contrast(palette.Brush(textKey), palette.Brush(surface));
                Assert.True(ratio >= 4.5, $"{themeName}: {textKey} on {surface} has contrast {ratio:F2} (< 4.5)");
            }
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_AccentBrushesMeetContrastOnSurfaces(string themeName)
    {
        var palette = Load(themeName);
        var surfaces = new[] { "CardBgBrush", "PanelBgBrush", "WindowBgBrush" };
        foreach (var accent in new[] { "AccentBlueBrush", "AccentRedBrush", "AccentGreenBrush", "AccentOrangeBrush", "AccentCyanBrush", "AccentPurpleBrush", "AccentYellowBrush" })
        {
            foreach (var surface in surfaces)
            {
                double ratio = Contrast(palette.Brush(accent), palette.Brush(surface));
                Assert.True(ratio >= 4.5, $"{themeName}: {accent} on {surface} has contrast {ratio:F2} (< 4.5)");
            }
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_WhiteTextOnFilledButtonsMeetsContrast(string themeName)
    {
        var palette = Load(themeName);
        foreach (var buttonBg in new[]
                 {
                     "AccentButtonBrush", "AccentButtonHoverBrush", "AccentButtonPressedBrush",
                     "DangerButtonBrush", "DangerButtonHoverBrush", "DangerButtonPressedBrush"
                 })
        {
            double ratio = Contrast("#FFFFFF", palette.Brush(buttonBg));
            Assert.True(ratio >= 4.5, $"{themeName}: white text on {buttonBg} has contrast {ratio:F2} (< 4.5)");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_FocusRingMeetsNonTextContrast(string themeName)
    {
        var palette = Load(themeName);
        foreach (var surface in new[] { "CardBgBrush", "PanelBgBrush", "WindowBgBrush" })
        {
            double ratio = Contrast(palette.Brush("FocusRingBrush"), palette.Brush(surface));
            Assert.True(ratio >= 3.0, $"{themeName}: FocusRingBrush on {surface} has contrast {ratio:F2} (< 3.0)");
        }
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_SelectedSurfacesMeetTextContrast(string themeName)
    {
        var palette = Load(themeName);
        foreach (string key in new[] { "SelectedBgBrush", "SelectedBgHoverBrush" })
        {
            Assert.True(palette.Brushes.ContainsKey(key), $"{themeName} is missing {key}");
            double ratio = Contrast(palette.Brush("TextPrimaryBrush"), palette.Brush(key));
            Assert.True(ratio >= 4.5, $"{themeName}: TextPrimaryBrush on {key} has contrast {ratio:F2} (< 4.5)");
        }
        Assert.True(palette.Brushes.ContainsKey("HairlineStrongBrush"), $"{themeName} is missing HairlineStrongBrush (resize grip bar)");
    }

    [Theory]
    [MemberData(nameof(ThemeNames))]
    public void Theme_SecondaryTextAndToolIconsMeetContrastOnChromeSurfaces(string themeName)
    {
        // Rest-state toolbar tools, tabs and captions use TextSecondaryBrush for both text and LineIcon strokes.
        var palette = Load(themeName);
        foreach (var surface in new[] { "ToolbarBgBrush", "SidebarBgBrush", "PanelBgBrush", "CardBgBrush", "ControlBgBrush", "TitleBarBgBrush" })
        {
            double ratio = Contrast(palette.Brush("TextSecondaryBrush"), palette.Brush(surface));
            Assert.True(ratio >= 4.5, $"{themeName}: TextSecondaryBrush on {surface} has contrast {ratio:F2} (< 4.5)");
        }
    }

    [Fact]
    public void ContrastFormula_MatchesKnownValues()
    {
        Assert.Equal(21.0, Contrast("#FFFFFF", "#000000"), 1);
        Assert.Equal(1.0, Contrast("#777777", "#777777"), 2);
    }
}
