using System;

namespace VirtualPathCore.Services;

/// <summary>
/// Resolved render-quality state shared between the view model, the PBR/shadow
/// renderer and the presentation post-process pass.
/// </summary>
public readonly record struct RenderQualityState(
    bool ShadowsEnabled,
    int ShadowMapSize,
    bool ProceduralDetail,
    bool PostProcessingEnabled,
    float RenderScale)
{
    public static RenderQualityState Default => new(true, 1024, true, true, 1f);

    public static RenderQualityState FromSettings(bool proceduralDetail, bool postProcessing, float renderScale, string? shadowQuality)
    {
        int size = GraphicsQuality.ShadowMapSizeFor(shadowQuality);
        return new RenderQualityState(size > 0, size, proceduralDetail, postProcessing, Math.Clamp(renderScale, 0.5f, 1.5f));
    }
}

/// <summary>Resolved values applied by a graphics quality preset.</summary>
public readonly record struct GraphicsPresetValues(
    float RenderScale,
    int MsaaSamples,
    string ShadowQuality,
    bool PostProcessing,
    bool ProceduralDetail);

/// <summary>
/// Pure helpers for graphics quality presets, shadow map resolutions and render-scale
/// options. Kept UI-free so the settings window, view model and tests share one mapping.
/// </summary>
public static class GraphicsQuality
{
    public const float MinRenderScale = 0.5f;
    public const float MaxRenderScale = 1.5f;
    public const string DefaultPreset = "High";
    public const string DefaultShadowQuality = "Medium";

    public static readonly string[] PresetNames = { "Performance", "Balanced", "High", "Ultra", "Custom" };
    public static readonly string[] ShadowQualityNames = { "Off", "Low", "Medium", "High" };
    public static readonly float[] RenderScaleOptions = { 0.50f, 0.65f, 0.75f, 1.00f, 1.50f };
    public static readonly int[] MsaaOptions = { 1, 2, 4, 8, 16 };

    public static int ShadowMapSizeFor(string? quality) => NormalizeShadowQuality(quality) switch
    {
        "Off" => 0,
        "Low" => 512,
        "High" => 2048,
        _ => 1024
    };

    public static string NormalizeShadowQuality(string? quality)
    {
        if (string.IsNullOrWhiteSpace(quality)) return DefaultShadowQuality;
        foreach (var name in ShadowQualityNames)
        {
            if (string.Equals(name, quality, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        return DefaultShadowQuality;
    }

    public static string NormalizePreset(string? preset)
    {
        if (string.IsNullOrWhiteSpace(preset)) return DefaultPreset;
        foreach (var name in PresetNames)
        {
            if (string.Equals(name, preset, StringComparison.OrdinalIgnoreCase))
                return name;
        }
        return DefaultPreset;
    }

    public static GraphicsPresetValues ForPreset(string? preset) => NormalizePreset(preset) switch
    {
        "Performance" => new GraphicsPresetValues(0.65f, 1, "Off", false, false),
        "Balanced" => new GraphicsPresetValues(0.75f, 2, "Low", true, true),
        "Ultra" => new GraphicsPresetValues(1.00f, 8, "High", true, true),
        "Custom" => new GraphicsPresetValues(1.00f, 4, "Medium", true, true),
        _ => new GraphicsPresetValues(1.00f, 4, "Medium", true, true)
    };

    /// <summary>Return the preset matching the given values, or "Custom" when none match.</summary>
    public static string DetectPreset(float renderScale, int msaaSamples, string? shadowQuality, bool postProcessing, bool proceduralDetail)
    {
        string shadow = NormalizeShadowQuality(shadowQuality);
        foreach (var name in PresetNames)
        {
            if (name == "Custom") continue;
            var values = ForPreset(name);
            if (MathF.Abs(values.RenderScale - renderScale) < 0.001f
                && values.MsaaSamples == msaaSamples
                && values.ShadowQuality == shadow
                && values.PostProcessing == postProcessing
                && values.ProceduralDetail == proceduralDetail)
                return name;
        }
        return "Custom";
    }

    public static string RenderScaleLabel(float scale) => $"{MathF.Round(scale * 100f)}%";
}
