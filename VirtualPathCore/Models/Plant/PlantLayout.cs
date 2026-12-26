using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Plant;

/// <summary>Where a station lives inside the plant tree.</summary>
public sealed record PlantStationLocation(
    PlantZone Zone,
    PlantLine Line,
    PlantStation Station,
    int ZoneIndex,
    int LineIndex,
    int StationIndex);

/// <summary>
/// Root of the plant hierarchy: Plant → Zone → Line → Station → Equipment instances.
/// All lengths are millimetres and angles degrees in a right-handed, Y-up coordinate system
/// (the same convention as the Scenario v1 contract). Node ids are stable strings that are
/// unique across the whole plant (<c>zone_1</c>, <c>line_1</c>, <c>st_10</c>, <c>eqp_1</c>, ...).
/// </summary>
public sealed class PlantLayout
{
    public const string CurrentSchemaVersion = "1.0";
    public const string DefaultId = "plant_1";

    public string SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Id { get; set; } = DefaultId;
    public string Name { get; set; } = "Plant";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    public List<PlantZone> Zones { get; set; } = new();

    /// <summary>
    /// Optional CAD provenance of the last import applied to this plant (source file, format, cache paths,
    /// statistics). Null for hand-built plants and older project files; omitted from JSON when absent.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlantCadSource? CadSource { get; set; }

    public static PlantLayout Create(string name = "Plant", string? id = null) => new()
    {
        Id = string.IsNullOrWhiteSpace(id) ? DefaultId : id!,
        Name = string.IsNullOrWhiteSpace(name) ? "Plant" : name
    };

    // ---------- add ----------

    /// <summary>Create a zone with the next free <c>zone_N</c> id (unless <paramref name="id"/> is given) and append it.</summary>
    public PlantZone AddZone(string? name = null, string? id = null)
    {
        var zone = new PlantZone { Id = id ?? "", Name = name ?? "" };
        AddZone(zone);
        if (string.IsNullOrWhiteSpace(zone.Name)) zone.Name = zone.Id;
        return zone;
    }

    /// <summary>Append an existing zone subtree; empty ids anywhere in the subtree are generated, duplicates/invalid ids throw.</summary>
    public PlantZone AddZone(PlantZone zone)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var ids = new HashSet<string>(AllIds(), StringComparer.Ordinal);
        RegisterZoneIds(zone, ids);
        Zones ??= new List<PlantZone>();
        Zones.Add(zone);
        return zone;
    }

    /// <summary>Create a line with the next free <c>line_N</c> id and append it to the zone.</summary>
    public PlantLine AddLine(string zoneId, string? name = null, string? id = null)
    {
        var line = new PlantLine { Id = id ?? "", Name = name ?? "" };
        AddLine(zoneId, line);
        if (string.IsNullOrWhiteSpace(line.Name)) line.Name = line.Id;
        return line;
    }

    /// <summary>Append an existing line subtree (auto-assigning missing ids) to the zone.</summary>
    public PlantLine AddLine(string zoneId, PlantLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var zone = FindZone(zoneId) ?? throw new KeyNotFoundException($"Zone '{zoneId}' was not found.");
        var ids = new HashSet<string>(AllIds(), StringComparer.Ordinal);
        RegisterLineIds(line, ids);
        zone.Lines ??= new List<PlantLine>();
        zone.Lines.Add(line);
        return line;
    }

    /// <summary>Create a station with the next free <c>st_N0</c> id (st_10, st_20, ...) and append it to the line.</summary>
    public PlantStation AddStation(string lineId, string modelId, string? name = null, string? id = null)
    {
        var station = new PlantStation { Id = id ?? "", ModelId = modelId ?? "" };
        AddStation(lineId, station);
        station.Name = string.IsNullOrWhiteSpace(name) ? station.Id : name!;
        return station;
    }

    /// <summary>Append an existing station (auto-assigning missing ids, including child equipment) to the line.</summary>
    public PlantStation AddStation(string lineId, PlantStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        var line = FindLine(lineId) ?? throw new KeyNotFoundException($"Line '{lineId}' was not found.");
        var ids = new HashSet<string>(AllIds(), StringComparer.Ordinal);
        RegisterStationIds(station, ids);
        line.Stations ??= new List<PlantStation>();
        line.Stations.Add(station);
        return station;
    }

    /// <summary>Create child equipment with the next free <c>eqp_N</c> id and append it to the station.</summary>
    public PlantEquipment AddEquipment(string stationId, string modelId, string? name = null, string? id = null)
    {
        var equipment = new PlantEquipment { Id = id ?? "", ModelId = modelId ?? "" };
        AddEquipment(stationId, equipment);
        equipment.Name = string.IsNullOrWhiteSpace(name) ? equipment.Id : name!;
        return equipment;
    }

    /// <summary>Append existing child equipment (auto-assigning a missing id) to the station.</summary>
    public PlantEquipment AddEquipment(string stationId, PlantEquipment equipment)
    {
        ArgumentNullException.ThrowIfNull(equipment);
        var station = FindStation(stationId) ?? throw new KeyNotFoundException($"Station '{stationId}' was not found.");
        var ids = new HashSet<string>(AllIds(), StringComparer.Ordinal);
        RegisterEquipmentIds(equipment, ids);
        station.Equipment ??= new List<PlantEquipment>();
        station.Equipment.Add(equipment);
        return equipment;
    }

    // ---------- remove (cascades to descendants) ----------

    public bool RemoveZone(string zoneId)
    {
        int index = Zones?.FindIndex(z => z != null && z.Id == zoneId) ?? -1;
        if (index < 0) return false;
        Zones!.RemoveAt(index);
        return true;
    }

    public bool RemoveLine(string lineId)
    {
        if (Zones == null) return false;
        foreach (var zone in Zones)
        {
            if (zone?.Lines == null) continue;
            int index = zone.Lines.FindIndex(l => l != null && l.Id == lineId);
            if (index >= 0)
            {
                zone.Lines.RemoveAt(index);
                return true;
            }
        }
        return false;
    }

    public bool RemoveStation(string stationId)
    {
        if (Zones == null) return false;
        foreach (var zone in Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (var line in zone.Lines)
            {
                if (line?.Stations == null) continue;
                int index = line.Stations.FindIndex(s => s != null && s.Id == stationId);
                if (index >= 0)
                {
                    line.Stations.RemoveAt(index);
                    return true;
                }
            }
        }
        return false;
    }

    public bool RemoveEquipment(string equipmentId)
    {
        if (Zones == null) return false;
        foreach (var zone in Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (var line in zone.Lines)
            {
                if (line?.Stations == null) continue;
                foreach (var station in line.Stations)
                {
                    if (station?.Equipment == null) continue;
                    int index = station.Equipment.FindIndex(e => e != null && e.Id == equipmentId);
                    if (index >= 0)
                    {
                        station.Equipment.RemoveAt(index);
                        return true;
                    }
                }
            }
        }
        return false;
    }

    // ---------- move (reorder / reparent) ----------

    /// <summary>Move a zone to <paramref name="newIndex"/> (clamped to the valid range).</summary>
    public bool MoveZone(string zoneId, int newIndex)
    {
        if (Zones == null) return false;
        int index = Zones.FindIndex(z => z != null && z.Id == zoneId);
        if (index < 0) return false;
        var zone = Zones[index];
        Zones.RemoveAt(index);
        Zones.Insert(Math.Clamp(newIndex, 0, Zones.Count), zone);
        return true;
    }

    /// <summary>Move a line to <paramref name="newIndex"/> inside <paramref name="targetZoneId"/> (may be the same zone).</summary>
    public bool MoveLine(string lineId, string targetZoneId, int newIndex)
    {
        var located = FindLineWithZone(lineId);
        var target = FindZone(targetZoneId);
        if (located == null || target == null) return false;
        var (zone, line) = located.Value;
        zone.Lines!.Remove(line);
        target.Lines ??= new List<PlantLine>();
        target.Lines.Insert(Math.Clamp(newIndex, 0, target.Lines.Count), line);
        return true;
    }

    /// <summary>Move a station to <paramref name="newIndex"/> inside <paramref name="targetLineId"/> (may be the same line).</summary>
    public bool MoveStation(string stationId, string targetLineId, int newIndex)
    {
        var location = LocateStation(stationId);
        var target = FindLine(targetLineId);
        if (location == null || target == null) return false;
        location.Line.Stations!.RemoveAt(location.StationIndex);
        target.Stations ??= new List<PlantStation>();
        target.Stations.Insert(Math.Clamp(newIndex, 0, target.Stations.Count), location.Station);
        return true;
    }

    /// <summary>Move child equipment to <paramref name="newIndex"/> inside <paramref name="targetStationId"/> (may be the same station).</summary>
    public bool MoveEquipment(string equipmentId, string targetStationId, int newIndex)
    {
        var located = FindEquipmentWithStation(equipmentId);
        var target = FindStation(targetStationId);
        if (located == null || target == null) return false;
        var (station, equipment) = located.Value;
        station.Equipment!.Remove(equipment);
        target.Equipment ??= new List<PlantEquipment>();
        target.Equipment.Insert(Math.Clamp(newIndex, 0, target.Equipment.Count), equipment);
        return true;
    }

    // ---------- lookup / enumeration ----------

    public PlantZone? FindZone(string? id)
    {
        if (string.IsNullOrEmpty(id) || Zones == null) return null;
        foreach (var zone in Zones)
            if (zone != null && zone.Id == id) return zone;
        return null;
    }

    public PlantLine? FindLine(string? id) => FindLineWithZone(id)?.Line;

    public PlantStation? FindStation(string? id) => LocateStation(id)?.Station;

    public PlantStationLocation? LocateStation(string? stationId)
    {
        if (string.IsNullOrEmpty(stationId) || Zones == null) return null;
        for (int zi = 0; zi < Zones.Count; zi++)
        {
            var zone = Zones[zi];
            if (zone?.Lines == null) continue;
            for (int li = 0; li < zone.Lines.Count; li++)
            {
                var line = zone.Lines[li];
                if (line?.Stations == null) continue;
                for (int si = 0; si < line.Stations.Count; si++)
                {
                    var station = line.Stations[si];
                    if (station != null && station.Id == stationId)
                        return new PlantStationLocation(zone, line, station, zi, li, si);
                }
            }
        }
        return null;
    }

    public PlantEquipment? FindEquipment(string? id) => FindEquipmentWithStation(id)?.Equipment;

    /// <summary>True when <paramref name="id"/> is used by the plant root, a zone, line, station or equipment node.</summary>
    public bool ContainsId(string? id)
        => (!string.IsNullOrEmpty(id) && id == Id) || FindZone(id) != null || FindLine(id) != null || FindStation(id) != null || FindEquipment(id) != null;

    public IEnumerable<PlantLine> EnumerateLines()
    {
        if (Zones == null) yield break;
        foreach (var zone in Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (var line in zone.Lines)
                if (line != null) yield return line;
        }
    }

    public IEnumerable<PlantStation> EnumerateStations()
    {
        foreach (var line in EnumerateLines())
        {
            if (line.Stations == null) continue;
            foreach (var station in line.Stations)
                if (station != null) yield return station;
        }
    }

    public IEnumerable<PlantEquipment> EnumerateEquipment()
    {
        foreach (var station in EnumerateStations())
        {
            if (station.Equipment == null) continue;
            foreach (var equipment in station.Equipment)
                if (equipment != null) yield return equipment;
        }
    }

    /// <summary>All non-empty node ids currently present in the plant (including the root id).</summary>
    public IEnumerable<string> AllIds()
    {
        if (!string.IsNullOrEmpty(Id)) yield return Id;
        if (Zones == null) yield break;
        foreach (var zone in Zones)
        {
            if (zone == null) continue;
            if (!string.IsNullOrEmpty(zone.Id)) yield return zone.Id;
            if (zone.Lines == null) continue;
            foreach (var line in zone.Lines)
            {
                if (line == null) continue;
                if (!string.IsNullOrEmpty(line.Id)) yield return line.Id;
                if (line.Stations == null) continue;
                foreach (var station in line.Stations)
                {
                    if (station == null) continue;
                    if (!string.IsNullOrEmpty(station.Id)) yield return station.Id;
                    if (station.Equipment == null) continue;
                    foreach (var equipment in station.Equipment)
                        if (equipment != null && !string.IsNullOrEmpty(equipment.Id)) yield return equipment.Id;
                }
            }
        }
    }

    // ---------- validation / copy ----------

    public IReadOnlyList<ValidationIssue> Validate() => PlantLayoutValidator.Validate(this);

    /// <summary>Throw a <see cref="PlantValidationException"/> when <see cref="Validate"/> reports any issue.</summary>
    public void EnsureValid()
    {
        var issues = Validate();
        if (issues.Count > 0) throw new PlantValidationException(issues);
    }

    public PlantLayout Clone()
    {
        var clone = new PlantLayout
        {
            SchemaVersion = SchemaVersion,
            Id = Id,
            Name = Name,
            Description = Description,
            CadSource = CadSource?.Clone(),
            Zones = new List<PlantZone>()
        };
        if (Zones != null)
        {
            foreach (var zone in Zones)
                if (zone != null) clone.Zones.Add(zone.Clone());
        }
        return clone;
    }

    /// <summary>Repair null collections/value objects after deserializing a hand-edited or partial document.</summary>
    public void Normalize()
    {
        Zones ??= new List<PlantZone>();
        Zones.RemoveAll(z => z == null);
        foreach (var zone in Zones)
        {
            zone.Lines ??= new List<PlantLine>();
            zone.Lines.RemoveAll(l => l == null);
            foreach (var line in zone.Lines)
            {
                line.Stations ??= new List<PlantStation>();
                line.Stations.RemoveAll(s => s == null);
                foreach (var station in line.Stations)
                {
                    station.Transform ??= new StationTransform();
                    station.Footprint ??= new StationFootprint();
                    station.Tags ??= new List<string>();
                    station.Equipment ??= new List<PlantEquipment>();
                    station.Equipment.RemoveAll(e => e == null);
                    foreach (var equipment in station.Equipment)
                    {
                        equipment.Transform ??= new StationTransform();
                        equipment.Tags ??= new List<string>();
                    }
                }
            }
        }
    }

    // ---------- private helpers ----------

    private (PlantZone Zone, PlantLine Line)? FindLineWithZone(string? id)
    {
        if (string.IsNullOrEmpty(id) || Zones == null) return null;
        foreach (var zone in Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (var line in zone.Lines)
                if (line != null && line.Id == id) return (zone, line);
        }
        return null;
    }

    private (PlantStation Station, PlantEquipment Equipment)? FindEquipmentWithStation(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        foreach (var station in EnumerateStations())
        {
            if (station.Equipment == null) continue;
            foreach (var equipment in station.Equipment)
                if (equipment != null && equipment.Id == id) return (station, equipment);
        }
        return null;
    }

    private static void RegisterZoneIds(PlantZone zone, HashSet<string> ids)
    {
        EnsureNodeId(zone.Id, PlantNodeKind.Zone, ids, id => zone.Id = id, "zone");
        zone.Lines ??= new List<PlantLine>();
        for (int i = 0; i < zone.Lines.Count; i++)
        {
            var line = zone.Lines[i] ?? throw new PlantValidationException("node_required", $"zone '{zone.Id}'.lines[{i}]", "Line entry is null.");
            RegisterLineIds(line, ids);
        }
    }

    private static void RegisterLineIds(PlantLine line, HashSet<string> ids)
    {
        EnsureNodeId(line.Id, PlantNodeKind.Line, ids, id => line.Id = id, "line");
        line.Stations ??= new List<PlantStation>();
        for (int i = 0; i < line.Stations.Count; i++)
        {
            var station = line.Stations[i] ?? throw new PlantValidationException("node_required", $"line '{line.Id}'.stations[{i}]", "Station entry is null.");
            RegisterStationIds(station, ids);
        }
    }

    private static void RegisterStationIds(PlantStation station, HashSet<string> ids)
    {
        EnsureNodeId(station.Id, PlantNodeKind.Station, ids, id => station.Id = id, "station");
        station.Transform ??= new StationTransform();
        station.Footprint ??= new StationFootprint();
        station.Tags ??= new List<string>();
        station.Equipment ??= new List<PlantEquipment>();
        for (int i = 0; i < station.Equipment.Count; i++)
        {
            var equipment = station.Equipment[i] ?? throw new PlantValidationException("node_required", $"station '{station.Id}'.equipment[{i}]", "Equipment entry is null.");
            RegisterEquipmentIds(equipment, ids);
        }
    }

    private static void RegisterEquipmentIds(PlantEquipment equipment, HashSet<string> ids)
    {
        EnsureNodeId(equipment.Id, PlantNodeKind.Equipment, ids, id => equipment.Id = id, "equipment");
        equipment.Transform ??= new StationTransform();
        equipment.Tags ??= new List<string>();
    }

    private static void EnsureNodeId(string? current, PlantNodeKind kind, HashSet<string> ids, Action<string> assign, string label)
    {
        if (string.IsNullOrWhiteSpace(current))
        {
            string generated = PlantIdGenerator.NextId(kind, ids);
            assign(generated);
            ids.Add(generated);
            return;
        }
        if (!PlantIds.IsValid(current))
            throw new PlantValidationException("id_invalid", kind.ToString().ToLowerInvariant() + ".id", $"Invalid {label} id '{current}'; expected [A-Za-z][A-Za-z0-9_.-]* (max 128 characters).");
        if (!ids.Add(current))
            throw new PlantValidationException("duplicate_id", kind.ToString().ToLowerInvariant() + ".id", $"The {label} id '{current}' is already used in this plant.");
    }
}
