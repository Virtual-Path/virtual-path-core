using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Equipment;

/// <summary>
/// One entry of the equipment model library manifest (<c>equipment-library.json</c>).
/// <see cref="Id"/> is the full versioned identifier (<c>eq.cnc.vmc850@1.2.0</c>) and must agree with <see cref="Version"/>.
/// <see cref="Source"/> is either a documented <c>builtin:</c> procedural reference (see
/// <c>BuiltinEquipmentSources</c>) or a path relative to the manifest directory pointing at a <c>.glb</c> / <c>.gltf</c> file.
/// <see cref="ContentHash"/> is the lowercase SHA-256 hex of the referenced file, or a deterministic
/// metadata hash when the source is builtin / the file does not exist (see <c>EquipmentLibrary.ComputeContentHash</c>).
/// </summary>
public sealed class EquipmentModelDefinition
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public string Source { get; set; } = "";

    /// <summary>Optional preview image path relative to the manifest directory.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ThumbnailPath { get; set; }

    public EquipmentFootprint Footprint { get; set; } = new();

    /// <summary>Minimum required free gap around the footprint in millimetres.</summary>
    public float Clearance { get; set; }

    public List<string> Tags { get; set; } = new();

    /// <summary>Semantic version <c>major.minor.patch</c>; must match the <c>@version</c> suffix of <see cref="Id"/>.</summary>
    public string Version { get; set; } = "";

    /// <summary>Lowercase 64-character SHA-256 hex digest (file bytes or deterministic metadata hash).</summary>
    public string ContentHash { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    /// <summary>Base id without the <c>@version</c> suffix (empty when <see cref="Id"/> is not parseable).</summary>
    [JsonIgnore]
    public string BaseId => EquipmentModelId.TryParse(Id, out string baseId, out _) ? baseId : "";

    public EquipmentModelDefinition Clone() => new()
    {
        Id = Id,
        Name = Name,
        Category = Category,
        Source = Source,
        ThumbnailPath = ThumbnailPath,
        Footprint = (Footprint ?? new EquipmentFootprint()).Clone(),
        Clearance = Clearance,
        Tags = new List<string>(Tags ?? new List<string>()),
        Version = Version,
        ContentHash = ContentHash,
        Description = Description
    };

    /// <summary>Create a definition with a correctly formatted <c>baseId@version</c> id.</summary>
    public static EquipmentModelDefinition Create(
        string baseId,
        string version,
        string name,
        string category,
        string source,
        float width,
        float depth,
        float height,
        float clearance = 0f,
        IEnumerable<string>? tags = null,
        string? description = null,
        string? thumbnailPath = null) => new()
    {
        Id = EquipmentModelId.Format(baseId, version),
        Version = version,
        Name = name,
        Category = category,
        Source = source,
        Footprint = new EquipmentFootprint { Width = width, Depth = depth, Height = height },
        Clearance = clearance,
        Tags = tags == null ? new List<string>() : new List<string>(tags),
        Description = description,
        ThumbnailPath = thumbnailPath
    };
}

/// <summary>Equipment envelope in millimetres: width along X, depth along Z, height along Y (all &ge; 0).</summary>
public sealed class EquipmentFootprint
{
    public float Width { get; set; }
    public float Depth { get; set; }
    public float Height { get; set; }

    public EquipmentFootprint Clone() => new() { Width = Width, Depth = Depth, Height = Height };
}
