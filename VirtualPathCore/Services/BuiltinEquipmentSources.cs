using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using VirtualPathCore.Models.Equipment;

namespace VirtualPathCore.Services;

public enum BuiltinEquipmentSourceKind
{
    /// <summary>An entry of <see cref="PartsLibrary"/> (<c>builtin:part/&lt;partId&gt;</c>).</summary>
    Part,

    /// <summary>A procedural scene of <see cref="IndustrialSceneGenerator"/> (<c>builtin:scene/&lt;sceneId&gt;</c>).</summary>
    IndustrialScene,

    /// <summary>A documented placeholder for a model that has no procedural generator yet (<c>builtin:placeholder/&lt;name&gt;</c>).</summary>
    Placeholder
}

/// <summary>Resolution record for a <c>builtin:</c> equipment source.</summary>
public sealed record BuiltinEquipmentSource(
    string Source,
    BuiltinEquipmentSourceKind Kind,
    string Target,
    string Description)
{
    public bool IsPlaceholder => Kind == BuiltinEquipmentSourceKind.Placeholder;
    public bool IsReal => Kind != BuiltinEquipmentSourceKind.Placeholder;
}

/// <summary>
/// Registry of the <c>builtin:</c> sources that actually exist in Virtual Path Core. Real entries are derived
/// from <see cref="PartsLibrary.All"/> and the <see cref="IndustrialSceneType"/> values, so a manifest can never
/// point at an invented builtin id. Missing single-equipment models are represented by documented
/// <c>builtin:placeholder/&lt;name&gt;</c> entries until dedicated procedural generators land.
/// </summary>
public static class BuiltinEquipmentSources
{
    public const string Prefix = "builtin:";
    public const string PartPrefix = Prefix + "part/";
    public const string ScenePrefix = Prefix + "scene/";
    public const string PlaceholderPrefix = Prefix + "placeholder/";

    public static IReadOnlyList<BuiltinEquipmentSource> All { get; } = BuildAll();

    private static readonly Dictionary<string, BuiltinEquipmentSource> Index =
        All.ToDictionary(s => s.Source, StringComparer.Ordinal);

    public static bool IsBuiltin(string? source)
        => source != null && source.StartsWith(Prefix, StringComparison.Ordinal);

    public static bool IsKnown(string? source)
        => source != null && Index.ContainsKey(source);

    public static BuiltinEquipmentSource? Find(string? source)
        => source != null && Index.TryGetValue(source, out var info) ? info : null;

    public static bool TryGet(string? source, out BuiltinEquipmentSource info)
    {
        if (source != null && Index.TryGetValue(source, out var found))
        {
            info = found;
            return true;
        }
        info = null!;
        return false;
    }

    public static bool IsPlaceholder(string? source) => Find(source)?.IsPlaceholder ?? false;
    public static bool IsReal(string? source) => Find(source)?.IsReal ?? false;

    public static string GetPartSource(string partId) => PartPrefix + partId;

    public static string GetSceneSource(IndustrialSceneType type) => ScenePrefix + GetSceneId(type);

    /// <summary>Kebab-case scene id for an <see cref="IndustrialSceneType"/> (e.g. <c>InspectionLine</c> → <c>inspection-line</c>).</summary>
    public static string GetSceneId(IndustrialSceneType type) => ToKebabCase(type.ToString());

    /// <summary>Parse a kebab-case scene id (e.g. <c>inspection-line</c>) back to <see cref="IndustrialSceneType"/>.</summary>
    public static bool TryGetSceneType(string? sceneId, out IndustrialSceneType type)
    {
        type = default;
        if (string.IsNullOrWhiteSpace(sceneId)) return false;
        string pascal = FromKebabCase(sceneId);
        return Enum.TryParse(pascal, ignoreCase: true, out type) && Enum.IsDefined(type);
    }

    private static IReadOnlyList<BuiltinEquipmentSource> BuildAll()
    {
        var list = new List<BuiltinEquipmentSource>();

        // Real procedural parts: derived from PartsLibrary.All so the registry cannot drift from the code.
        foreach (var part in PartsLibrary.All)
        {
            list.Add(new BuiltinEquipmentSource(
                PartPrefix + part.Id,
                BuiltinEquipmentSourceKind.Part,
                part.Id,
                $"PartsLibrary built-in part '{part.Id}' ({part.TitleKey} / {part.CategoryKey})."));
        }

        // Real procedural scenes: one entry per IndustrialSceneType.
        foreach (var type in Enum.GetValues<IndustrialSceneType>())
        {
            string sceneId = GetSceneId(type);
            list.Add(new BuiltinEquipmentSource(
                ScenePrefix + sceneId,
                BuiltinEquipmentSourceKind.IndustrialScene,
                type.ToString(),
                $"IndustrialSceneGenerator scene '{sceneId}' (IndustrialSceneType.{type})."));
        }

        // Documented placeholders for equipment without a dedicated procedural generator yet.
        AddPlaceholder(list, "sorter-delta",
            "No delta-robot sorter generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");
        AddPlaceholder(list, "packer-carton",
            "No case-packer generator exists in Core yet; the closest procedural parts are 'carton' and the palletizing scene.");
        AddPlaceholder(list, "wrapper-stretch",
            "No stretch-wrapper generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");
        AddPlaceholder(list, "cnc-lathe",
            "No CNC lathe generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");
        AddPlaceholder(list, "cnc-vmc850",
            "No vertical machining centre generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");
        AddPlaceholder(list, "washer-ultrasonic",
            "No ultrasonic washer generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");
        AddPlaceholder(list, "marker-laser",
            "No laser marking station generator exists in Core yet; footprint/clearance are reserved from the Scenario v1 examples.");

        return list;
    }

    private static void AddPlaceholder(List<BuiltinEquipmentSource> list, string name, string description)
        => list.Add(new BuiltinEquipmentSource(PlaceholderPrefix + name, BuiltinEquipmentSourceKind.Placeholder, name, description));

    private static string ToKebabCase(string value)
    {
        var builder = new StringBuilder(value.Length + 4);
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (char.IsUpper(c))
            {
                if (i > 0) builder.Append('-');
                builder.Append(char.ToLowerInvariant(c));
            }
            else
            {
                builder.Append(c);
            }
        }
        return builder.ToString();
    }

    private static string FromKebabCase(string value)
    {
        var builder = new StringBuilder(value.Length);
        bool upperNext = true;
        foreach (char c in value)
        {
            if (c == '-' || c == '_' || c == ' ')
            {
                upperNext = true;
                continue;
            }
            builder.Append(upperNext ? char.ToUpperInvariant(c) : c);
            upperNext = false;
        }
        return builder.ToString();
    }
}
