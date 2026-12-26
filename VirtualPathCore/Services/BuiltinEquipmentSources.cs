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

    /// <summary>A dedicated single-equipment procedural mesh (<c>builtin:equip/&lt;kind&gt;</c>) built by <see cref="EquipmentMeshFactory"/>.</summary>
    Equipment,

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
/// from <see cref="PartsLibrary.All"/>, the <see cref="IndustrialSceneType"/> values and the dedicated
/// single-equipment generators of <see cref="EquipmentMeshFactory"/> (<c>builtin:equip/&lt;kind&gt;</c>), so a
/// manifest can never point at an invented builtin id. <c>builtin:placeholder/&lt;name&gt;</c> entries stay
/// registered as the explicit fallback for manifests that still reference an older placeholder source.
/// </summary>
public static class BuiltinEquipmentSources
{
    public const string Prefix = "builtin:";
    public const string PartPrefix = Prefix + "part/";
    public const string ScenePrefix = Prefix + "scene/";
    public const string EquipPrefix = Prefix + "equip/";
    public const string PlaceholderPrefix = Prefix + "placeholder/";

    /// <summary>Dedicated single-equipment procedural generators: kind id (the <c>builtin:equip/&lt;kind&gt;</c> suffix) + description.</summary>
    private static readonly (string Kind, string Description)[] EquipmentGenerators =
    {
        ("sorter-delta", "Procedural delta sorter mesh: central base cabinet, four angled chute arms, collection bins and an indicator post."),
        ("packer-carton", "Procedural carton case packer mesh: conveyor bed, gantry frame with sealing head, carton magazine and control box."),
        ("wrapper-stretch", "Procedural stretch wrapper mesh: round turntable and base, film mast with carriage, wrapped pallet load and safety ring/posts."),
        ("cnc-lathe", "Procedural CNC lathe mesh: enclosed base with sliding-door window, spindle/chuck cylinder, control panel on an arm and chip tray."),
        ("cnc-vmc850", "Procedural vertical machining centre mesh: enclosure with front door/window, spindle head column, worktable, control panel with screen and coolant tank."),
        ("washer-ultrasonic", "Procedural ultrasonic washer mesh: tank, hinged lid, control box and basket handle."),
        ("marker-laser", "Procedural laser marker mesh: cabinet base, column, laser head with lens, work table and safety window.")
    };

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

    /// <summary>Source id of a dedicated procedural equipment generator (<c>builtin:equip/&lt;kind&gt;</c>).</summary>
    public static string GetEquipSource(string kind) => EquipPrefix + kind;

    /// <summary>True for the kinds registered in <see cref="EquipmentGenerators"/>.</summary>
    public static bool IsKnownEquipmentKind(string? kind)
        => !string.IsNullOrEmpty(kind) && EquipmentGenerators.Any(e => string.Equals(e.Kind, kind, StringComparison.Ordinal));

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

        // Dedicated single-equipment procedural meshes.
        foreach (var (kind, description) in EquipmentGenerators)
        {
            list.Add(new BuiltinEquipmentSource(
                GetEquipSource(kind),
                BuiltinEquipmentSourceKind.Equipment,
                kind,
                description));
        }

        // Legacy placeholder sources: kept registered so old manifests still validate and render the placeholder shell;
        // the starter manifest points these models at builtin:equip/<kind> instead.
        AddPlaceholder(list, "sorter-delta",
            "Legacy placeholder source for delta sorters (old manifests only; renders the placeholder shell — use builtin:equip/sorter-delta).");
        AddPlaceholder(list, "packer-carton",
            "Legacy placeholder source for carton case packers (old manifests only; use builtin:equip/packer-carton).");
        AddPlaceholder(list, "wrapper-stretch",
            "Legacy placeholder source for stretch wrappers (old manifests only; use builtin:equip/wrapper-stretch).");
        AddPlaceholder(list, "cnc-lathe",
            "Legacy placeholder source for CNC lathes (old manifests only; use builtin:equip/cnc-lathe).");
        AddPlaceholder(list, "cnc-vmc850",
            "Legacy placeholder source for vertical machining centres (old manifests only; use builtin:equip/cnc-vmc850).");
        AddPlaceholder(list, "washer-ultrasonic",
            "Legacy placeholder source for ultrasonic washers (old manifests only; use builtin:equip/washer-ultrasonic).");
        AddPlaceholder(list, "marker-laser",
            "Legacy placeholder source for laser marking stations (old manifests only; use builtin:equip/marker-laser).");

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
