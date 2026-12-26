using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using VirtualPathCore.Models.Equipment;

namespace VirtualPathCore.Models.Plant;

/// <summary>Node kinds of the plant hierarchy (used for id generation and validation messages).</summary>
public enum PlantNodeKind
{
    Zone,
    Line,
    Station,
    Equipment
}

/// <summary>Id syntax for plant nodes: <c>[A-Za-z][A-Za-z0-9_.-]*</c>, at most 128 characters.</summary>
public static class PlantIds
{
    public const int MaxLength = 128;

    private static readonly Regex Pattern = new(
        @"^[A-Za-z][A-Za-z0-9_.-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public static bool IsValid(string? id)
        => !string.IsNullOrEmpty(id) && id.Length <= MaxLength && Pattern.IsMatch(id);
}

/// <summary>
/// Generates the next free human-readable plant node id. Existing ids are scanned for the prefix and
/// the highest numeric suffix wins: zones <c>zone_1, zone_2, ...</c>, lines <c>line_1, ...</c>,
/// stations <c>st_10, st_20, ...</c> (step 10, matching the Scenario v1 examples) and equipment <c>eqp_1, ...</c>.
/// </summary>
public static class PlantIdGenerator
{
    public const string ZonePrefix = "zone_";
    public const string LinePrefix = "line_";
    public const string StationPrefix = "st_";
    public const string EquipmentPrefix = "eqp_";
    public const int ZoneStart = 1;
    public const int LineStart = 1;
    public const int StationStart = 10;
    public const int EquipmentStart = 1;
    public const int StationStep = 10;

    public static string NextZoneId(PlantLayout plant) => NextId(ZonePrefix, RequirePlant(plant).AllIds(), ZoneStart, 1);
    public static string NextLineId(PlantLayout plant) => NextId(LinePrefix, RequirePlant(plant).AllIds(), LineStart, 1);
    public static string NextStationId(PlantLayout plant) => NextId(StationPrefix, RequirePlant(plant).AllIds(), StationStart, StationStep);
    public static string NextEquipmentId(PlantLayout plant) => NextId(EquipmentPrefix, RequirePlant(plant).AllIds(), EquipmentStart, 1);

    public static string NextZoneId(IEnumerable<string>? existingIds) => NextId(ZonePrefix, existingIds, ZoneStart, 1);
    public static string NextLineId(IEnumerable<string>? existingIds) => NextId(LinePrefix, existingIds, LineStart, 1);
    public static string NextStationId(IEnumerable<string>? existingIds) => NextId(StationPrefix, existingIds, StationStart, StationStep);
    public static string NextEquipmentId(IEnumerable<string>? existingIds) => NextId(EquipmentPrefix, existingIds, EquipmentStart, 1);

    public static string NextId(PlantNodeKind kind, IEnumerable<string>? existingIds) => kind switch
    {
        PlantNodeKind.Zone => NextZoneId(existingIds),
        PlantNodeKind.Line => NextLineId(existingIds),
        PlantNodeKind.Station => NextStationId(existingIds),
        PlantNodeKind.Equipment => NextEquipmentId(existingIds),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown plant node kind.")
    };

    /// <summary>Next id for an arbitrary <paramref name="prefix"/> + numeric suffix (step applied after the highest suffix).</summary>
    public static string NextId(string prefix, IEnumerable<string>? existingIds, int start = 1, int step = 1)
    {
        if (prefix == null) throw new ArgumentNullException(nameof(prefix));
        if (step <= 0) throw new ArgumentOutOfRangeException(nameof(step), "Step must be > 0.");

        bool found = false;
        int max = int.MinValue;
        if (existingIds != null)
        {
            foreach (string? id in existingIds)
            {
                if (id == null || !id.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var suffix = id.AsSpan(prefix.Length);
                if (int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
                {
                    found = true;
                    if (number > max) max = number;
                }
            }
        }

        int next = found ? Math.Max(max + step, start) : start;
        return prefix + next.ToString(CultureInfo.InvariantCulture);
    }

    private static PlantLayout RequirePlant(PlantLayout plant)
        => plant ?? throw new ArgumentNullException(nameof(plant));
}

/// <summary>Thrown by tree operations and <see cref="PlantLayout.EnsureValid"/> when ids or fields violate the plant rules.</summary>
public sealed class PlantValidationException : Exception
{
    public IReadOnlyList<ValidationIssue> Issues { get; }

    public PlantValidationException(IReadOnlyList<ValidationIssue> issues)
        : base("Plant validation failed: " + string.Join("; ", issues.Select(i => $"{(string.IsNullOrEmpty(i.Path) ? "(root)" : i.Path)}: {i.Message}")))
    {
        Issues = issues ?? Array.Empty<ValidationIssue>();
    }

    public PlantValidationException(string code, string path, string message)
        : this(new[] { new ValidationIssue(code, path, message) })
    {
    }
}

/// <summary>Validates a <see cref="PlantLayout"/> (ids, model references, transforms, footprints, process descriptors, buffers, tags).</summary>
public static class PlantLayoutValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(PlantLayout? plant)
    {
        var issues = new List<ValidationIssue>();
        if (plant == null)
        {
            issues.Add(new ValidationIssue("plant_required", "", "Plant layout is null."));
            return issues;
        }

        if (plant.SchemaVersion != PlantLayout.CurrentSchemaVersion)
            issues.Add(new ValidationIssue("unsupported_schema_version", "schemaVersion",
                $"Expected schemaVersion '{PlantLayout.CurrentSchemaVersion}' but found '{plant.SchemaVersion}'."));

        var ids = new HashSet<string>(StringComparer.Ordinal);
        CheckId(plant.Id, "id", issues, ids);
        if (string.IsNullOrWhiteSpace(plant.Name))
            issues.Add(new ValidationIssue("name_required", "name", "Plant name is required."));

        var zones = plant.Zones ?? new List<PlantZone>();
        for (int zi = 0; zi < zones.Count; zi++)
        {
            var zone = zones[zi];
            string zonePath = $"zones[{zi}]";
            if (zone == null)
            {
                issues.Add(new ValidationIssue("node_required", zonePath, "Zone entry is null."));
                continue;
            }
            CheckId(zone.Id, zonePath + ".id", issues, ids);

            var lines = zone.Lines ?? new List<PlantLine>();
            for (int li = 0; li < lines.Count; li++)
            {
                var line = lines[li];
                string linePath = $"{zonePath}.lines[{li}]";
                if (line == null)
                {
                    issues.Add(new ValidationIssue("node_required", linePath, "Line entry is null."));
                    continue;
                }
                CheckId(line.Id, linePath + ".id", issues, ids);

                var stations = line.Stations ?? new List<PlantStation>();
                for (int si = 0; si < stations.Count; si++)
                {
                    var station = stations[si];
                    string stationPath = $"{linePath}.stations[{si}]";
                    if (station == null)
                    {
                        issues.Add(new ValidationIssue("node_required", stationPath, "Station entry is null."));
                        continue;
                    }
                    ValidateStation(station, stationPath, issues, ids);
                }
            }
        }

        return issues;
    }

    private static void ValidateStation(PlantStation station, string path, List<ValidationIssue> issues, HashSet<string> ids)
    {
        CheckId(station.Id, path + ".id", issues, ids);
        ValidateModelId(station.ModelId, path + ".modelId", "Station", issues);
        ValidateTransform(station.Transform, path + ".transform", issues);
        ValidateFootprint(station.Footprint, path + ".footprint", issues);
        if (station.Process != null)
        {
            string? error = station.Process.Validate();
            if (error != null) issues.Add(new ValidationIssue("process_invalid", path + ".process", error));
        }
        ValidateBuffer(station.Buffer, path + ".buffer", issues);
        ValidateTags(station.Tags, path + ".tags", issues);

        var equipment = station.Equipment ?? new List<PlantEquipment>();
        for (int ei = 0; ei < equipment.Count; ei++)
        {
            var item = equipment[ei];
            string equipmentPath = $"{path}.equipment[{ei}]";
            if (item == null)
            {
                issues.Add(new ValidationIssue("node_required", equipmentPath, "Equipment entry is null."));
                continue;
            }
            CheckId(item.Id, equipmentPath + ".id", issues, ids);
            ValidateModelId(item.ModelId, equipmentPath + ".modelId", "Equipment", issues);
            ValidateTransform(item.Transform, equipmentPath + ".transform", issues);
            ValidateTags(item.Tags, equipmentPath + ".tags", issues);
        }
    }

    private static void ValidateModelId(string? modelId, string path, string owner, List<ValidationIssue> issues)
    {
        if (string.IsNullOrWhiteSpace(modelId))
            issues.Add(new ValidationIssue("model_id_required", path, $"{owner} modelId is required."));
        else if (!EquipmentModelId.IsValid(modelId))
            issues.Add(new ValidationIssue("model_id_invalid", path, $"'{modelId}' is not a valid equipment model id (expected eq.name or eq.name@major.minor.patch)."));
    }

    private static void ValidateTransform(StationTransform? transform, string path, List<ValidationIssue> issues)
    {
        if (transform == null)
        {
            issues.Add(new ValidationIssue("transform_required", path, "Transform is required."));
            return;
        }
        CheckFinite(transform.Pos.X, path + ".pos[0]", "Position X", issues);
        CheckFinite(transform.Pos.Y, path + ".pos[1]", "Position Y", issues);
        CheckFinite(transform.Pos.Z, path + ".pos[2]", "Position Z", issues);
        CheckFinite(transform.RotY, path + ".rotY", "Rotation Y", issues);
        if (!float.IsFinite(transform.Scale) || transform.Scale <= 0f)
            issues.Add(new ValidationIssue("scale_invalid", path + ".scale", "Scale must be a finite number > 0."));
    }

    private static void ValidateFootprint(StationFootprint? footprint, string path, List<ValidationIssue> issues)
    {
        if (footprint == null)
        {
            issues.Add(new ValidationIssue("footprint_required", path, "Footprint is required."));
            return;
        }
        if (!float.IsFinite(footprint.Size.X) || footprint.Size.X <= 0f)
            issues.Add(new ValidationIssue("footprint_width_invalid", path + ".size[0]", "Footprint width (X) must be a finite number > 0 mm."));
        if (!float.IsFinite(footprint.Size.Y) || footprint.Size.Y <= 0f)
            issues.Add(new ValidationIssue("footprint_depth_invalid", path + ".size[1]", "Footprint depth (Z) must be a finite number > 0 mm."));
        if (!float.IsFinite(footprint.Clearance) || footprint.Clearance < 0f)
            issues.Add(new ValidationIssue("clearance_invalid", path + ".clearance", "Clearance must be a finite number >= 0 mm."));
    }

    private static void ValidateBuffer(StationBuffer? buffer, string path, List<ValidationIssue> issues)
    {
        if (buffer == null) return;
        if (buffer.In != null && buffer.In.Capacity < 0)
            issues.Add(new ValidationIssue("buffer_capacity_invalid", path + ".in.capacity", "Inbound buffer capacity must be >= 0."));
        if (buffer.Out != null && buffer.Out.Capacity < 0)
            issues.Add(new ValidationIssue("buffer_capacity_invalid", path + ".out.capacity", "Outbound buffer capacity must be >= 0."));
    }

    private static void ValidateTags(List<string>? tags, string path, List<ValidationIssue> issues)
    {
        if (tags == null) return;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < tags.Count; i++)
        {
            string? tag = tags[i];
            if (string.IsNullOrWhiteSpace(tag))
                issues.Add(new ValidationIssue("tag_invalid", $"{path}[{i}]", "Tag must not be empty."));
            else if (tag.Length > 64)
                issues.Add(new ValidationIssue("tag_invalid", $"{path}[{i}]", "Tag must be at most 64 characters."));
            else if (!seen.Add(tag))
                issues.Add(new ValidationIssue("tag_duplicate", $"{path}[{i}]", $"Tag '{tag}' is listed more than once."));
        }
    }

    private static void CheckId(string? id, string path, List<ValidationIssue> issues, HashSet<string> ids)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            issues.Add(new ValidationIssue("id_required", path, "Id is required."));
            return;
        }
        if (!PlantIds.IsValid(id))
        {
            issues.Add(new ValidationIssue("id_invalid", path, $"Id '{id}' must match [A-Za-z][A-Za-z0-9_.-]* and be at most 128 characters."));
            return;
        }
        if (!ids.Add(id))
            issues.Add(new ValidationIssue("duplicate_id", path, $"Id '{id}' is used more than once in this plant."));
    }

    private static void CheckFinite(float value, string path, string label, List<ValidationIssue> issues)
    {
        if (!float.IsFinite(value))
            issues.Add(new ValidationIssue("transform_value_invalid", path, $"{label} must be a finite number."));
    }
}
