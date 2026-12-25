using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;

namespace VirtualPathCore.Services;

/// <summary>
/// In-process plant geometry service: per-station oriented footprints (OBB) / AABB, pairwise overlap and
/// clearance checks, aisle width checks and JSON geometry export. Pure and UI-free.
/// <para>
/// The rules are a 1:1 port of the <c>virtual-path-sim</c> <c>ScenarioValidator</c> layout checks so the
/// editor and the simulator agree on every result: footprints are rectangles of <c>footprint.size</c>
/// centred on <c>transform.pos</c> X/Z and rotated by <c>rotY</c>; overlap uses the Separating Axis
/// Theorem (touching rectangles do not overlap); the edge-to-edge gap must be at least
/// <c>max(clearanceA, clearanceB)</c>; an aisle whose <c>width</c> is below <c>minWidth</c> violates
/// <c>AISLE_WIDTH_BELOW_MIN</c>. The tolerance is <c>1e-9</c> mm (same as the sim).
/// </para>
/// </summary>
public static class PlantGeometryService
{
    /// <summary>Tolerance used by the sim layout validator (millimetres).</summary>
    public const double Epsilon = 1e-9;

    /// <summary>Envelope height used when the equipment model is unknown or has no height (matches the placeholder builder).</summary>
    public const double DefaultHeightMm = 1800.0;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------- OBB construction ----------

    /// <summary>Footprint OBB of a station from <c>transform.pos</c> (X/Z), <c>transform.rotY</c> and <c>footprint.size</c>.</summary>
    public static OrientedFootprint FootprintOf(PlantStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        StationTransform transform = station.Transform ?? new StationTransform();
        StationFootprint footprint = station.Footprint ?? new StationFootprint();
        return new OrientedFootprint(
            transform.Pos.X, transform.Pos.Z,
            footprint.Width, footprint.Depth,
            transform.RotY,
            Math.Max(0f, footprint.Clearance));
    }

    // ---------- SAT overlap + edge-to-edge distance (sim parity) ----------

    /// <summary>True when the two rectangles intersect with positive area. Rectangles that only touch are not overlapping.</summary>
    public static bool Overlaps(OrientedFootprint a, OrientedFootprint b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return !SeparatedOnAxis(a, b, a.AxisX.X, a.AxisX.Z)
               && !SeparatedOnAxis(a, b, a.AxisZ.X, a.AxisZ.Z)
               && !SeparatedOnAxis(a, b, b.AxisX.X, b.AxisX.Z)
               && !SeparatedOnAxis(a, b, b.AxisZ.X, b.AxisZ.Z);
    }

    /// <summary>
    /// Shortest edge-to-edge distance between two rectangles in millimetres (minimum point-to-segment
    /// distance between their edges, exact for arbitrary rotation); 0 when they overlap or touch.
    /// </summary>
    public static double Distance(OrientedFootprint a, OrientedFootprint b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (Overlaps(a, b))
            return 0.0;

        GeometryPoint2[] ca = a.Corners();
        GeometryPoint2[] cb = b.Corners();
        double best = double.PositiveInfinity;
        for (int i = 0; i < 4; i++)
        {
            for (int j = 0; j < 4; j++)
            {
                int nextJ = (j + 1) % 4;
                best = Math.Min(best, PointToSegmentDistance(ca[i], cb[j], cb[nextJ]));
                best = Math.Min(best, PointToSegmentDistance(cb[i], ca[j], ca[nextJ]));
            }
        }
        return best;
    }

    private static bool SeparatedOnAxis(OrientedFootprint a, OrientedFootprint b, double axisX, double axisZ)
    {
        double centerDistance = Math.Abs((b.CenterX - a.CenterX) * axisX + (b.CenterZ - a.CenterZ) * axisZ);
        double radiusA = RadiusOnAxis(a, axisX, axisZ);
        double radiusB = RadiusOnAxis(b, axisX, axisZ);
        return centerDistance >= radiusA + radiusB - Epsilon;
    }

    private static double RadiusOnAxis(OrientedFootprint obb, double axisX, double axisZ)
        => obb.HalfWidth * Math.Abs(obb.AxisX.X * axisX + obb.AxisX.Z * axisZ)
           + obb.HalfDepth * Math.Abs(obb.AxisZ.X * axisX + obb.AxisZ.Z * axisZ);

    private static double PointToSegmentDistance(GeometryPoint2 p, GeometryPoint2 a, GeometryPoint2 b)
    {
        double dx = b.X - a.X;
        double dy = b.Z - a.Z;
        double lengthSquared = dx * dx + dy * dy;
        double t = lengthSquared == 0.0 ? 0.0 : ((p.X - a.X) * dx + (p.Z - a.Z) * dy) / lengthSquared;
        t = Math.Max(0.0, Math.Min(1.0, t));
        double closestX = a.X + t * dx;
        double closestY = a.Z + t * dy;
        return Math.Sqrt((p.X - closestX) * (p.X - closestX) + (p.Z - closestY) * (p.Z - closestY));
    }

    // ---------- pairwise checks ----------

    /// <summary>Edge-to-edge gap between two stations in millimetres (0 when their footprints overlap).</summary>
    public static double EdgeGap(PlantStation a, PlantStation b) => Distance(FootprintOf(a), FootprintOf(b));

    /// <summary>Evaluate overlap and clearance for one pair of stations.</summary>
    public static PlantGeometryPairResult EvaluatePair(PlantStation a, PlantStation b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        OrientedFootprint fa = FootprintOf(a);
        OrientedFootprint fb = FootprintOf(b);
        bool overlaps = Overlaps(fa, fb);
        double gap = overlaps ? 0.0 : Distance(fa, fb);
        double required = Math.Max(fa.Clearance, fb.Clearance);
        return new PlantGeometryPairResult
        {
            StationA = a.Id,
            StationB = b.Id,
            Overlaps = overlaps,
            EdgeGapMm = gap,
            RequiredClearanceMm = required,
            ClearanceSatisfied = !overlaps && gap + Epsilon >= required
        };
    }

    /// <summary>All station pairs in declaration order (zone → line → station).</summary>
    public static IReadOnlyList<PlantGeometryPairResult> EvaluatePairs(PlantLayout plant)
    {
        ArgumentNullException.ThrowIfNull(plant);
        var results = new List<PlantGeometryPairResult>();
        if (plant.Zones == null) return results;
        var stations = plant.EnumerateStations().ToList();
        for (int i = 0; i < stations.Count; i++)
        {
            for (int j = i + 1; j < stations.Count; j++)
                results.Add(EvaluatePair(stations[i], stations[j]));
        }
        return results;
    }

    /// <summary>
    /// Check every station pair (overlap first, then clearance) and every supplied aisle, returning
    /// sim-compatible violations (<c>LAYOUT_FOOTPRINT_OVERLAP</c>, <c>LAYOUT_CLEARANCE_VIOLATION</c>,
    /// <c>AISLE_WIDTH_BELOW_MIN</c>). Pairs come before aisles, in declaration order.
    /// </summary>
    public static IReadOnlyList<PlantGeometryViolation> CheckLayout(PlantLayout plant, IEnumerable<ScenarioAisle>? aisles = null)
    {
        ArgumentNullException.ThrowIfNull(plant);
        var violations = new List<PlantGeometryViolation>();
        if (plant.Zones != null)
        {
            var stations = plant.EnumerateStations().ToList();
            for (int i = 0; i < stations.Count; i++)
            {
                for (int j = i + 1; j < stations.Count; j++)
                {
                    PlantStation a = stations[i];
                    PlantStation b = stations[j];
                    string[] entityIds = new[] { a.Id, b.Id }.OrderBy(id => id, StringComparer.Ordinal).ToArray();
                    string nameA = entityIds[0];
                    string nameB = entityIds.Length > 1 ? entityIds[1] : nameA;

                    PlantGeometryPairResult pair = EvaluatePair(a, b);
                    if (pair.Overlaps)
                    {
                        violations.Add(new PlantGeometryViolation
                        {
                            Code = PlantGeometryRuleCodes.FootprintOverlap,
                            EntityIds = entityIds.ToList(),
                            Message = $"Stations {nameA} and {nameB} footprints overlap.",
                            FixHint = $"Move stations {nameA} and {nameB} apart so that their footprints no longer intersect."
                        });
                        continue;
                    }
                    if (pair.EdgeGapMm + Epsilon < pair.RequiredClearanceMm)
                    {
                        violations.Add(new PlantGeometryViolation
                        {
                            Code = PlantGeometryRuleCodes.ClearanceViolation,
                            EntityIds = entityIds.ToList(),
                            Message = $"Stations {nameA} and {nameB} are {FormatNumber(pair.EdgeGapMm)} mm apart, below the required clearance of {FormatNumber(pair.RequiredClearanceMm)} mm.",
                            FixHint = $"Increase the spacing between {nameA} and {nameB} to at least {FormatNumber(pair.RequiredClearanceMm)} mm.",
                            GapMm = pair.EdgeGapMm,
                            RequiredMm = pair.RequiredClearanceMm
                        });
                    }
                }
            }
        }
        violations.AddRange(CheckAisles(aisles));
        return violations;
    }

    /// <summary>Alias of <see cref="CheckLayout"/> for callers that only query layout overlaps / clearance problems.</summary>
    public static IReadOnlyList<PlantGeometryViolation> QueryOverlaps(PlantLayout plant, IEnumerable<ScenarioAisle>? aisles = null)
        => CheckLayout(plant, aisles);

    /// <summary>Aisle width checks: <c>width + epsilon &lt; minWidth</c> yields <c>AISLE_WIDTH_BELOW_MIN</c> (aisles without minWidth are skipped).</summary>
    public static IReadOnlyList<PlantGeometryViolation> CheckAisles(IEnumerable<ScenarioAisle>? aisles)
    {
        var violations = new List<PlantGeometryViolation>();
        if (aisles == null) return violations;
        foreach (ScenarioAisle? aisle in aisles)
        {
            if (aisle == null || aisle.MinWidth is not double minWidth) continue;
            if (!double.IsFinite(aisle.Width) || !double.IsFinite(minWidth)) continue;
            if (aisle.Width + Epsilon < minWidth)
            {
                violations.Add(new PlantGeometryViolation
                {
                    Code = PlantGeometryRuleCodes.AisleWidthBelowMin,
                    EntityIds = string.IsNullOrEmpty(aisle.Id) ? new List<string>() : new List<string> { aisle.Id },
                    Message = $"Aisle {aisle.Id} is {FormatNumber(aisle.Width)} mm wide but requires at least {FormatNumber(minWidth)} mm.",
                    FixHint = $"Widen {aisle.Id} to at least {FormatNumber(minWidth)} mm or remove blocking equipment.",
                    GapMm = aisle.Width,
                    RequiredMm = minWidth
                });
            }
        }
        return violations;
    }

    // ---------- bbox + export ----------

    /// <summary>Envelope height in millimetres used for the 3D AABB: model height when known, otherwise 1800 mm.</summary>
    public static double EnvelopeHeight(PlantStation station, EquipmentLibrary? library = null)
    {
        EquipmentModelDefinition? model = library?.Find(station.ModelId);
        float height = model?.Footprint?.Height ?? 0f;
        return height > 0f ? height : DefaultHeightMm;
    }

    /// <summary>3D axis-aligned bounding box of one station, or null when the station is not in the plant.</summary>
    public static StationBoundingBox? QueryBbox(PlantLayout plant, string stationId, EquipmentLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(plant);
        PlantStationLocation? location = plant.LocateStation(stationId);
        if (location == null) return null;
        PlantStation station = location.Station;
        OrientedFootprint obb = FootprintOf(station);
        (double minX, double minZ, double maxX, double maxZ) = obb.Aabb();
        double baseY = station.Transform?.Pos.Y ?? 0f;
        double maxY = baseY + EnvelopeHeight(station, library);
        return new StationBoundingBox
        {
            StationId = station.Id,
            Min = new[] { minX, baseY, minZ },
            Max = new[] { maxX, maxY, maxZ },
            Size = new[] { maxX - minX, maxY - baseY, maxZ - minZ }
        };
    }

    /// <summary>Per-station geometry (OBB corners, footprint AABB, 3D AABB) in declaration order.</summary>
    public static IReadOnlyList<StationGeometryExport> BuildStations(PlantLayout plant, EquipmentLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(plant);
        var result = new List<StationGeometryExport>();
        if (plant.Zones == null) return result;
        foreach (PlantZone zone in plant.Zones)
        {
            if (zone?.Lines == null) continue;
            foreach (PlantLine line in zone.Lines)
            {
                if (line?.Stations == null) continue;
                foreach (PlantStation station in line.Stations)
                {
                    if (station == null) continue;
                    result.Add(BuildStationGeometry(zone.Id, line.Id, station, library));
                }
            }
        }
        return result;
    }

    private static StationGeometryExport BuildStationGeometry(string zoneId, string lineId, PlantStation station, EquipmentLibrary? library)
    {
        OrientedFootprint obb = FootprintOf(station);
        GeometryPoint2[] corners = obb.Corners();
        (double minX, double minZ, double maxX, double maxZ) = obb.Aabb();
        double baseY = station.Transform?.Pos.Y ?? 0f;
        double height = EnvelopeHeight(station, library);
        return new StationGeometryExport
        {
            StationId = station.Id,
            Name = station.Name,
            ModelId = station.ModelId,
            ZoneId = zoneId,
            LineId = lineId,
            Position = new double[] { obb.CenterX, baseY, obb.CenterZ },
            RotationYDeg = obb.RotationDeg,
            FootprintSize = new[] { obb.Width, obb.Depth },
            Clearance = obb.Clearance,
            Height = height,
            Corners = corners.Select(c => new[] { c.X, c.Z }).ToArray(),
            FootprintAabb = new[] { minX, minZ, maxX, maxZ },
            AabbMin = new[] { minX, baseY, minZ },
            AabbMax = new[] { maxX, baseY + height, maxZ }
        };
    }

    /// <summary>Build the complete geometry document for a plant (stations, pairs, aisles, violations).</summary>
    public static PlantGeometryExport ExportGeometry(PlantLayout plant, EquipmentLibrary? library = null, IEnumerable<ScenarioAisle>? aisles = null)
    {
        ArgumentNullException.ThrowIfNull(plant);
        var aisleResults = new List<PlantGeometryAisleResult>();
        var aisleList = aisles?.Where(a => a != null).ToList() ?? new List<ScenarioAisle>();
        foreach (ScenarioAisle aisle in aisleList)
        {
            bool satisfied = aisle.MinWidth is not double minWidth || aisle.Width + Epsilon >= minWidth;
            aisleResults.Add(new PlantGeometryAisleResult
            {
                Id = aisle.Id ?? "",
                Name = aisle.Name,
                WidthMm = aisle.Width,
                MinWidthMm = aisle.MinWidth,
                Satisfied = satisfied
            });
        }

        return new PlantGeometryExport
        {
            PlantId = plant.Id,
            PlantName = plant.Name,
            Stations = BuildStations(plant, library).ToList(),
            Pairs = EvaluatePairs(plant).ToList(),
            Aisles = aisleResults,
            Violations = CheckLayout(plant, aisleList).ToList()
        };
    }

    /// <summary>Serialize <see cref="ExportGeometry"/> as indented camelCase JSON.</summary>
    public static string ExportGeometryJson(PlantLayout plant, EquipmentLibrary? library = null, IEnumerable<ScenarioAisle>? aisles = null)
        => JsonSerializer.Serialize(ExportGeometry(plant, library, aisles), JsonOptions);

    /// <summary>Parse a geometry export document previously produced by <see cref="ExportGeometryJson"/>.</summary>
    public static PlantGeometryExport ParseGeometryJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidOperationException("Geometry JSON is empty.");
        return JsonSerializer.Deserialize<PlantGeometryExport>(json, JsonOptions)
               ?? throw new InvalidOperationException("Geometry JSON is empty or invalid.");
    }

    private static string FormatNumber(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
