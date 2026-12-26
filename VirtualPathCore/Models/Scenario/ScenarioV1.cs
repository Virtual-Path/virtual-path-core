using System.Collections.Generic;
using System.Text.Json.Serialization;
using Silk.NET.Maths;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Models.Scenario;

/// <summary>
/// DTO for the <c>virtual-path-sim</c> Scenario v1 contract (schemaVersion <c>"1.0"</c>).
/// Property names serialize to the exact camelCase schema keys; optional properties are null when absent
/// in the source document and are omitted again on write, so unknown-field strict schema validation holds
/// for a parse → serialize round-trip. Enums are represented as strings (<c>"mm"</c>, <c>"s"</c>, <c>"Y"</c>,
/// <c>"constant"</c>, <c>"triangular"</c>, <c>"conveyor"</c>, ...) to keep the exact schema values.
/// </summary>
public sealed class ScenarioV1
{
    public const string CurrentSchemaVersion = "1.0";

    public string SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string ScenarioId { get; set; } = "";
    public string Name { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    public ScenarioUnits Units { get; set; } = new();
    public List<ScenarioZone> Zones { get; set; } = new();
    public List<ScenarioProduct> Products { get; set; } = new();
    public List<ScenarioOrder> Orders { get; set; } = new();
    public List<ScenarioShift> Shifts { get; set; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ScenarioAisle>? Aisles { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ScenarioConnection>? Connections { get; set; }

    public ScenarioSimulation Simulation { get; set; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ScenarioMetadata? Metadata { get; set; }

    public ScenarioV1 Clone()
    {
        var clone = new ScenarioV1
        {
            SchemaVersion = SchemaVersion,
            ScenarioId = ScenarioId,
            Name = Name,
            Description = Description,
            Units = (Units ?? new ScenarioUnits()).Clone(),
            Zones = new List<ScenarioZone>(),
            Products = new List<ScenarioProduct>(),
            Orders = new List<ScenarioOrder>(),
            Shifts = new List<ScenarioShift>(),
            Aisles = Aisles == null ? null : new List<ScenarioAisle>(),
            Connections = Connections == null ? null : new List<ScenarioConnection>(),
            Simulation = (Simulation ?? new ScenarioSimulation()).Clone(),
            Metadata = Metadata?.Clone()
        };
        if (Zones != null) foreach (var zone in Zones) if (zone != null) clone.Zones.Add(zone.Clone());
        if (Products != null) foreach (var product in Products) if (product != null) clone.Products.Add(product.Clone());
        if (Orders != null) foreach (var order in Orders) if (order != null) clone.Orders.Add(order.Clone());
        if (Shifts != null) foreach (var shift in Shifts) if (shift != null) clone.Shifts.Add(shift.Clone());
        if (Aisles != null) foreach (var aisle in Aisles) if (aisle != null) clone.Aisles!.Add(aisle.Clone());
        if (Connections != null) foreach (var connection in Connections) if (connection != null) clone.Connections!.Add(connection.Clone());
        return clone;
    }

    /// <summary>Repair null collections / value objects after deserializing a partial or hand-edited document.</summary>
    public void Normalize()
    {
        Units ??= new ScenarioUnits();
        Zones ??= new List<ScenarioZone>();
        Products ??= new List<ScenarioProduct>();
        Orders ??= new List<ScenarioOrder>();
        Shifts ??= new List<ScenarioShift>();
        Simulation ??= new ScenarioSimulation();
        Simulation.Seeds ??= new List<int>();

        Zones.RemoveAll(z => z == null);
        foreach (var zone in Zones)
        {
            zone.Lines ??= new List<ScenarioLine>();
            zone.Lines.RemoveAll(l => l == null);
            foreach (var line in zone.Lines)
            {
                line.Stations ??= new List<ScenarioStation>();
                line.Stations.RemoveAll(s => s == null);
                foreach (var station in line.Stations)
                {
                    station.Transform ??= new ScenarioTransform();
                    station.Footprint ??= new ScenarioFootprint();
                    station.Process ??= new StationProcess();
                    station.Tags?.RemoveAll(t => t == null);
                }
            }
        }

        Products.RemoveAll(p => p == null);
        foreach (var product in Products)
        {
            product.Route ??= new List<string>();
            product.Bom?.RemoveAll(b => b == null);
        }

        Orders.RemoveAll(o => o == null);
        Shifts.RemoveAll(s => s == null);
        foreach (var shift in Shifts)
            shift.Breaks?.RemoveAll(b => b == null);

        Aisles?.RemoveAll(a => a == null);
        Connections?.RemoveAll(c => c == null);
    }
}

public sealed class ScenarioUnits
{
    public const string Millimetres = "mm";
    public const string Seconds = "s";
    public const string YUp = "Y";

    public string Length { get; set; } = Millimetres;
    public string Time { get; set; } = Seconds;
    public string UpAxis { get; set; } = YUp;

    public ScenarioUnits Clone() => new() { Length = Length, Time = Time, UpAxis = UpAxis };
}

public sealed class ScenarioZone
{
    public string Id { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    public List<ScenarioLine> Lines { get; set; } = new();

    public ScenarioZone Clone()
    {
        var clone = new ScenarioZone { Id = Id, Name = Name, Lines = new List<ScenarioLine>() };
        if (Lines != null) foreach (var line in Lines) if (line != null) clone.Lines.Add(line.Clone());
        return clone;
    }
}

public sealed class ScenarioLine
{
    public string Id { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    public List<ScenarioStation> Stations { get; set; } = new();

    public ScenarioLine Clone()
    {
        var clone = new ScenarioLine { Id = Id, Name = Name, Stations = new List<ScenarioStation>() };
        if (Stations != null) foreach (var station in Stations) if (station != null) clone.Stations.Add(station.Clone());
        return clone;
    }
}

/// <summary>
/// Scenario v1 <c>transform</c>: <c>pos</c> is required, <c>rotY</c> (default 0) and <c>scale</c> (default 1)
/// are optional in the schema and stay null when absent so a parse → serialize round-trip does not invent them.
/// </summary>
public sealed class ScenarioTransform
{
    [JsonConverter(typeof(Vector3DJsonConverter))]
    public Vector3D<float> Pos { get; set; } = Vector3D<float>.Zero;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? RotY { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Scale { get; set; }

    [JsonIgnore] public float RotationY => RotY ?? 0f;
    [JsonIgnore] public float EffectiveScale => Scale ?? 1f;

    public ScenarioTransform Clone() => new() { Pos = Pos, RotY = RotY, Scale = Scale };
}

/// <summary>
/// Scenario v1 <c>footprint</c>: <c>size = [width (X), depth (Z)]</c> is required, <c>clearance</c>
/// (default 0) is optional and stays null when absent.
/// </summary>
public sealed class ScenarioFootprint
{
    [JsonConverter(typeof(Vector2DJsonConverter))]
    public Vector2D<float> Size { get; set; } = new(StationFootprint.DefaultWidth, StationFootprint.DefaultDepth);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? Clearance { get; set; }

    [JsonIgnore] public float EffectiveClearance => Clearance ?? 0f;

    public ScenarioFootprint Clone() => new() { Size = Size, Clearance = Clearance };
}

public sealed class ScenarioStation
{
    public string Id { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    public string ModelId { get; set; } = "";
    public ScenarioTransform Transform { get; set; } = new();
    public ScenarioFootprint Footprint { get; set; } = new();
    public StationProcess Process { get; set; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StationBuffer? Buffer { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Tags { get; set; }

    public ScenarioStation Clone() => new()
    {
        Id = Id,
        Name = Name,
        ModelId = ModelId,
        Transform = (Transform ?? new ScenarioTransform()).Clone(),
        Footprint = (Footprint ?? new ScenarioFootprint()).Clone(),
        Process = (Process ?? new StationProcess()).Clone(),
        Buffer = Buffer?.Clone(),
        Tags = Tags == null ? null : new List<string>(Tags)
    };
}

public sealed class ScenarioProduct
{
    public string Id { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>Ordered station ids visited by the product.</summary>
    public List<string> Route { get; set; } = new();

    /// <summary>Material ids consumed per unit (optional in the schema).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<string>? Bom { get; set; }

    public ScenarioProduct Clone() => new()
    {
        Id = Id,
        Name = Name,
        Route = Route == null ? new List<string>() : new List<string>(Route),
        Bom = Bom == null ? null : new List<string>(Bom)
    };
}

public sealed class ScenarioOrder
{
    public string Id { get; set; } = "";
    public string ProductId { get; set; } = "";
    public int Qty { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ReleaseAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? DueAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Priority { get; set; }

    public ScenarioOrder Clone() => new()
    {
        Id = Id,
        ProductId = ProductId,
        Qty = Qty,
        ReleaseAt = ReleaseAt,
        DueAt = DueAt,
        Priority = Priority
    };
}

public sealed class ScenarioShift
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    public double Start { get; set; }
    public double End { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<ScenarioShiftBreak>? Breaks { get; set; }

    public ScenarioShift Clone() => new()
    {
        Id = Id,
        Name = Name,
        Start = Start,
        End = End,
        Breaks = Breaks == null ? null : Breaks.ConvertAll(b => b?.Clone() ?? new ScenarioShiftBreak())
    };
}

public sealed class ScenarioShiftBreak
{
    public double Start { get; set; }
    public double End { get; set; }

    public ScenarioShiftBreak Clone() => new() { Start = Start, End = End };
}

public sealed class ScenarioAisle
{
    public string Id { get; set; } = "";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Name { get; set; }

    /// <summary>Actual clear width in millimetres.</summary>
    public double Width { get; set; }

    /// <summary>Required minimum width in millimetres (optional).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinWidth { get; set; }

    public ScenarioAisle Clone() => new() { Id = Id, Name = Name, Width = Width, MinWidth = MinWidth };
}

public sealed class ScenarioConnection
{
    public string From { get; set; } = "";
    public string To { get; set; } = "";

    /// <summary><c>conveyor</c> | <c>agv</c> | <c>manual</c> | <c>chute</c>; schema default <c>conveyor</c> when omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Type { get; set; }

    /// <summary>Deterministic travel time in seconds (schema default 0 when omitted).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? TravelTime { get; set; }

    public ScenarioConnection Clone() => new() { From = From, To = To, Type = Type, TravelTime = TravelTime };
}

public sealed class ScenarioSimulation
{
    public double Horizon { get; set; } = 28800;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Warmup { get; set; }

    public List<int> Seeds { get; set; } = new();

    /// <summary><c>minimal</c> | <c>standard</c> | <c>full</c>; schema default <c>standard</c> when omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Detail { get; set; }

    public ScenarioSimulation Clone() => new()
    {
        Horizon = Horizon,
        Warmup = Warmup,
        Seeds = Seeds == null ? new List<int>() : new List<int>(Seeds),
        Detail = Detail
    };
}

public sealed class ScenarioMetadata
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Author { get; set; }

    /// <summary>UTC ISO-8601 timestamp kept as the original string so the format round-trips exactly.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? CreatedAt { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Notes { get; set; }

    public ScenarioMetadata Clone() => new() { Author = Author, CreatedAt = CreatedAt, Notes = Notes };
}
