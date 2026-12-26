using System;
using System.Collections.Generic;
using System.Linq;
using Silk.NET.Maths;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.Models.Scenario;

namespace VirtualPathCore.Services;

/// <summary>Result of mapping a Scenario v1 document into the editable plant hierarchy.</summary>
public sealed class ScenarioImportResult
{
    public PlantLayout Plant { get; }

    /// <summary>Semantic issues found while importing (unknown equipment model ids, invalid process descriptors, dangling references, ...).</summary>
    public IReadOnlyList<ValidationIssue> Issues { get; }

    public bool IsValid => Issues.Count == 0;

    public ScenarioImportResult(PlantLayout plant, IReadOnlyList<ValidationIssue> issues)
    {
        Plant = plant ?? throw new ArgumentNullException(nameof(plant));
        Issues = issues ?? Array.Empty<ValidationIssue>();
    }
}

/// <summary>
/// Converts between the <c>virtual-path-sim</c> Scenario v1 DTO and the Core plant hierarchy
/// (<see cref="PlantLayout"/>). Mapping preserves zone / line / station ids, transforms, footprints,
/// process descriptors, buffers and tags; equipment model ids stay verbatim and are resolved against an
/// optional <see cref="EquipmentLibrary"/> during import.
/// </summary>
public static class ScenarioV1Mapper
{
    /// <summary>
    /// Map a parsed scenario to a <see cref="PlantLayout"/>. Stations with an unknown <c>modelId</c> (when a
    /// library is supplied) and other semantic problems are reported in <see cref="ScenarioImportResult.Issues"/>
    /// while the rest of the hierarchy is still built.
    /// </summary>
    public static ScenarioImportResult ToPlantLayout(ScenarioV1 scenario, EquipmentLibrary? library = null)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        var issues = new List<ValidationIssue>();

        if (scenario.SchemaVersion != ScenarioV1.CurrentSchemaVersion)
            issues.Add(new ValidationIssue("unsupported_schema_version", "schemaVersion",
                $"Expected schemaVersion '{ScenarioV1.CurrentSchemaVersion}' but found '{scenario.SchemaVersion}'."));

        var units = scenario.Units;
        if (units == null || units.Length != ScenarioUnits.Millimetres || units.Time != ScenarioUnits.Seconds || units.UpAxis != ScenarioUnits.YUp)
            issues.Add(new ValidationIssue("unsupported_units", "units", "Only units { length: \"mm\", time: \"s\", upAxis: \"Y\" } are supported."));

        var plant = new PlantLayout
        {
            SchemaVersion = PlantLayout.CurrentSchemaVersion,
            Id = string.IsNullOrWhiteSpace(scenario.ScenarioId) ? PlantLayout.DefaultId : scenario.ScenarioId!,
            Name = string.IsNullOrWhiteSpace(scenario.Name) ? "Plant" : scenario.Name!,
            Description = scenario.Description,
            Zones = new List<PlantZone>()
        };
        if (!PlantIds.IsValid(plant.Id))
        {
            issues.Add(new ValidationIssue("id_invalid", "scenarioId", $"Scenario id '{scenario.ScenarioId}' cannot be used as the plant id."));
            plant.Id = PlantLayout.DefaultId;
        }

        var seenNodeIds = new HashSet<string>(StringComparer.Ordinal);
        var stationIds = new HashSet<string>(StringComparer.Ordinal);

        var zones = scenario.Zones ?? new List<ScenarioZone>();
        for (int zi = 0; zi < zones.Count; zi++)
        {
            var zoneDto = zones[zi];
            string zonePath = $"zones[{zi}]";
            if (zoneDto == null)
            {
                issues.Add(new ValidationIssue("node_required", zonePath, "Zone entry is null."));
                continue;
            }

            string zoneId = ResolveNodeId(zoneDto.Id, zonePath + ".id", PlantNodeKind.Zone, seenNodeIds, issues);
            var zone = new PlantZone
            {
                Id = zoneId,
                Name = string.IsNullOrWhiteSpace(zoneDto.Name) ? zoneId : zoneDto.Name!,
                Lines = new List<PlantLine>()
            };

            var lines = zoneDto.Lines ?? new List<ScenarioLine>();
            for (int li = 0; li < lines.Count; li++)
            {
                var lineDto = lines[li];
                string linePath = $"{zonePath}.lines[{li}]";
                if (lineDto == null)
                {
                    issues.Add(new ValidationIssue("node_required", linePath, "Line entry is null."));
                    continue;
                }

                string lineId = ResolveNodeId(lineDto.Id, linePath + ".id", PlantNodeKind.Line, seenNodeIds, issues);
                var line = new PlantLine
                {
                    Id = lineId,
                    Name = string.IsNullOrWhiteSpace(lineDto.Name) ? lineId : lineDto.Name!,
                    Stations = new List<PlantStation>()
                };

                var stations = lineDto.Stations ?? new List<ScenarioStation>();
                for (int si = 0; si < stations.Count; si++)
                {
                    var stationDto = stations[si];
                    string stationPath = $"{linePath}.stations[{si}]";
                    if (stationDto == null)
                    {
                        issues.Add(new ValidationIssue("node_required", stationPath, "Station entry is null."));
                        continue;
                    }

                    string stationId = ResolveNodeId(stationDto.Id, stationPath + ".id", PlantNodeKind.Station, seenNodeIds, issues);
                    stationIds.Add(stationId);

                    string modelId = stationDto.ModelId ?? "";
                    EquipmentModelDefinition? model = null;
                    if (string.IsNullOrWhiteSpace(modelId))
                        issues.Add(new ValidationIssue("model_id_required", stationPath + ".modelId", "Station modelId is required."));
                    else if (!EquipmentModelId.IsValid(modelId))
                        issues.Add(new ValidationIssue("model_id_invalid", stationPath + ".modelId", $"'{modelId}' is not a valid equipment model id."));
                    else if (library != null)
                    {
                        model = library.Find(modelId);
                        if (model == null)
                            issues.Add(new ValidationIssue("unknown_model", stationPath + ".modelId", $"Equipment model '{modelId}' was not found in the library."));
                    }

                    string name = stationDto.Name ?? "";
                    if (string.IsNullOrWhiteSpace(name)) name = model?.Name ?? stationId;

                    var transform = new StationTransform
                    {
                        Pos = stationDto.Transform?.Pos ?? Vector3D<float>.Zero,
                        RotY = stationDto.Transform?.RotY ?? 0f,
                        Scale = stationDto.Transform?.Scale ?? 1f
                    };
                    var footprint = new StationFootprint
                    {
                        Size = stationDto.Footprint?.Size ?? new Vector2D<float>(StationFootprint.DefaultWidth, StationFootprint.DefaultDepth),
                        Clearance = stationDto.Footprint?.Clearance ?? 0f
                    };
                    ValidateStationGeometry(transform, footprint, stationPath, issues);

                    var process = (stationDto.Process ?? new StationProcess()).Clone();
                    string? processError = process.Validate();
                    if (processError != null)
                        issues.Add(new ValidationIssue("process_invalid", stationPath + ".process", processError));

                    ValidateBuffer(stationDto.Buffer, stationPath + ".buffer", issues);

                    var tags = stationDto.Tags == null ? new List<string>() : new List<string>(stationDto.Tags);
                    ValidateTags(tags, stationPath + ".tags", issues);

                    line.Stations.Add(new PlantStation
                    {
                        Id = stationId,
                        Name = name,
                        ModelId = modelId,
                        Transform = transform,
                        Footprint = footprint,
                        Process = process,
                        Buffer = stationDto.Buffer?.Clone(),
                        Tags = tags,
                        Equipment = new List<PlantEquipment>()
                    });
                }
                zone.Lines.Add(line);
            }
            plant.Zones.Add(zone);
        }

        // Cross references: product routes, connections and orders.
        var productIds = new HashSet<string>(StringComparer.Ordinal);
        var products = scenario.Products ?? new List<ScenarioProduct>();
        for (int pi = 0; pi < products.Count; pi++)
        {
            var product = products[pi];
            if (product == null)
            {
                issues.Add(new ValidationIssue("node_required", $"products[{pi}]", "Product entry is null."));
                continue;
            }
            if (!string.IsNullOrEmpty(product.Id)) productIds.Add(product.Id);
            var route = product.Route ?? new List<string>();
            for (int ri = 0; ri < route.Count; ri++)
            {
                if (!stationIds.Contains(route[ri] ?? ""))
                    issues.Add(new ValidationIssue("route_unknown_station", $"products[{pi}].route[{ri}]", $"Route references unknown station '{route[ri]}'."));
            }
        }

        var connections = scenario.Connections ?? new List<ScenarioConnection>();
        for (int ci = 0; ci < connections.Count; ci++)
        {
            var connection = connections[ci];
            if (connection == null)
            {
                issues.Add(new ValidationIssue("node_required", $"connections[{ci}]", "Connection entry is null."));
                continue;
            }
            if (!stationIds.Contains(connection.From ?? ""))
                issues.Add(new ValidationIssue("connection_unknown_station", $"connections[{ci}].from", $"Connection references unknown station '{connection.From}'."));
            if (!stationIds.Contains(connection.To ?? ""))
                issues.Add(new ValidationIssue("connection_unknown_station", $"connections[{ci}].to", $"Connection references unknown station '{connection.To}'."));
        }

        var orders = scenario.Orders ?? new List<ScenarioOrder>();
        for (int oi = 0; oi < orders.Count; oi++)
        {
            var order = orders[oi];
            if (order == null)
            {
                issues.Add(new ValidationIssue("node_required", $"orders[{oi}]", "Order entry is null."));
                continue;
            }
            if (!productIds.Contains(order.ProductId ?? ""))
                issues.Add(new ValidationIssue("order_unknown_product", $"orders[{oi}].productId", $"Order '{order.Id}' references unknown product '{order.ProductId}'."));
        }

        return new ScenarioImportResult(plant, issues);
    }

    /// <summary>
    /// Build a Scenario v1 document from a plant hierarchy. When <paramref name="template"/> is given its
    /// products, orders, shifts, aisles, connections, simulation and metadata are cloned and preserved while
    /// the zone/line/station hierarchy is regenerated from <paramref name="plant"/>. Without a template a minimal
    /// valid scenario is synthesised (one product routing through every station, one 8 h shift, default simulation).
    /// </summary>
    public static ScenarioV1 ToScenario(PlantLayout plant, ScenarioV1? template = null)
    {
        ArgumentNullException.ThrowIfNull(plant);
        plant.EnsureValid();

        var scenario = template?.Clone() ?? new ScenarioV1
        {
            SchemaVersion = ScenarioV1.CurrentSchemaVersion,
            ScenarioId = plant.Id,
            Name = plant.Name,
            Description = plant.Description,
            Units = new ScenarioUnits(),
            Simulation = new ScenarioSimulation { Horizon = 28800, Warmup = 0, Seeds = new List<int> { 1 }, Detail = "standard" }
        };

        scenario.SchemaVersion = ScenarioV1.CurrentSchemaVersion;
        scenario.ScenarioId = plant.Id;
        scenario.Name = plant.Name;
        scenario.Description = plant.Description ?? template?.Description;
        scenario.Units = new ScenarioUnits();
        scenario.Zones = new List<ScenarioZone>();

        foreach (var zone in plant.Zones)
        {
            var scenarioZone = new ScenarioZone
            {
                Id = zone.Id,
                Name = NullIfEmpty(zone.Name),
                Lines = new List<ScenarioLine>()
            };
            foreach (var line in zone.Lines)
            {
                var scenarioLine = new ScenarioLine
                {
                    Id = line.Id,
                    Name = NullIfEmpty(line.Name),
                    Stations = new List<ScenarioStation>()
                };
                foreach (var station in line.Stations)
                {
                    scenarioLine.Stations.Add(new ScenarioStation
                    {
                        Id = station.Id,
                        Name = NullIfEmpty(station.Name),
                        ModelId = station.ModelId,
                        Transform = new ScenarioTransform
                        {
                            Pos = station.Transform.Pos,
                            RotY = station.Transform.RotY,
                            Scale = station.Transform.Scale == 1f ? null : station.Transform.Scale
                        },
                        Footprint = new ScenarioFootprint
                        {
                            Size = station.Footprint.Size,
                            Clearance = station.Footprint.Clearance == 0f ? null : station.Footprint.Clearance
                        },
                        Process = station.Process?.Clone() ?? new StationProcess { CycleTime = ProcessTimeDistribution.Constant(0) },
                        Buffer = station.Buffer?.Clone(),
                        Tags = station.Tags != null && station.Tags.Count > 0 ? new List<string>(station.Tags) : null
                    });
                }
                scenarioZone.Lines.Add(scenarioLine);
            }
            scenario.Zones.Add(scenarioZone);
        }

        if (template == null)
        {
            var route = scenario.Zones
                .SelectMany(z => z.Lines)
                .SelectMany(l => l.Stations)
                .Select(s => s.Id)
                .ToList();
            scenario.Products = new List<ScenarioProduct>();
            if (route.Count > 0)
                scenario.Products.Add(new ScenarioProduct { Id = "p_1", Route = route });
            scenario.Orders = new List<ScenarioOrder>();
            scenario.Shifts = new List<ScenarioShift> { new ScenarioShift { Id = "shift_1", Start = 0, End = 28800 } };
        }

        return scenario;
    }

    // ---------- helpers ----------

    private static string ResolveNodeId(string? raw, string path, PlantNodeKind kind, HashSet<string> seen, List<ValidationIssue> issues)
    {
        string id = raw?.Trim() ?? "";
        if (id.Length == 0)
        {
            issues.Add(new ValidationIssue("id_required", path, "Id is required."));
            string generated = PlantIdGenerator.NextId(kind, seen);
            seen.Add(generated);
            return generated;
        }
        if (!PlantIds.IsValid(id))
        {
            issues.Add(new ValidationIssue("id_invalid", path, $"Id '{id}' must match [A-Za-z][A-Za-z0-9_.-]* (max 128 characters)."));
            string generated = PlantIdGenerator.NextId(kind, seen);
            seen.Add(generated);
            return generated;
        }
        if (!seen.Add(id))
        {
            issues.Add(new ValidationIssue("duplicate_id", path, $"Id '{id}' is already used in this scenario."));
            string generated = PlantIdGenerator.NextId(kind, seen);
            seen.Add(generated);
            return generated;
        }
        return id;
    }

    private static void ValidateStationGeometry(StationTransform transform, StationFootprint footprint, string path, List<ValidationIssue> issues)
    {
        if (!float.IsFinite(transform.Pos.X) || !float.IsFinite(transform.Pos.Y) || !float.IsFinite(transform.Pos.Z))
            issues.Add(new ValidationIssue("transform_value_invalid", path + ".transform.pos", "Position components must be finite numbers."));
        if (!float.IsFinite(transform.RotY))
            issues.Add(new ValidationIssue("transform_value_invalid", path + ".transform.rotY", "Rotation must be a finite number."));
        if (!float.IsFinite(transform.Scale) || transform.Scale <= 0f)
            issues.Add(new ValidationIssue("scale_invalid", path + ".transform.scale", "Scale must be a finite number > 0."));
        if (!float.IsFinite(footprint.Size.X) || footprint.Size.X <= 0f)
            issues.Add(new ValidationIssue("footprint_invalid", path + ".footprint.size[0]", "Footprint width (X) must be a finite number > 0 mm."));
        if (!float.IsFinite(footprint.Size.Y) || footprint.Size.Y <= 0f)
            issues.Add(new ValidationIssue("footprint_invalid", path + ".footprint.size[1]", "Footprint depth (Z) must be a finite number > 0 mm."));
        if (!float.IsFinite(footprint.Clearance) || footprint.Clearance < 0f)
            issues.Add(new ValidationIssue("footprint_invalid", path + ".footprint.clearance", "Clearance must be a finite number >= 0 mm."));
    }

    private static void ValidateBuffer(StationBuffer? buffer, string path, List<ValidationIssue> issues)
    {
        if (buffer == null) return;
        if (buffer.In != null && buffer.In.Capacity < 0)
            issues.Add(new ValidationIssue("buffer_capacity_invalid", path + ".in.capacity", "Inbound buffer capacity must be >= 0."));
        if (buffer.Out != null && buffer.Out.Capacity < 0)
            issues.Add(new ValidationIssue("buffer_capacity_invalid", path + ".out.capacity", "Outbound buffer capacity must be >= 0."));
    }

    private static void ValidateTags(List<string> tags, string path, List<ValidationIssue> issues)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < tags.Count; i++)
        {
            string tag = tags[i] ?? "";
            if (string.IsNullOrWhiteSpace(tag))
                issues.Add(new ValidationIssue("tag_invalid", $"{path}[{i}]", "Tag must not be empty."));
            else if (tag.Length > 64)
                issues.Add(new ValidationIssue("tag_invalid", $"{path}[{i}]", "Tag must be at most 64 characters."));
            else if (!seen.Add(tag))
                issues.Add(new ValidationIssue("tag_duplicate", $"{path}[{i}]", $"Tag '{tag}' is listed more than once."));
        }
    }

    private static string? NullIfEmpty(string? value) => string.IsNullOrEmpty(value) ? null : value;
}
