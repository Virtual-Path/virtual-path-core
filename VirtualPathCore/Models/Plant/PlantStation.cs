using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Silk.NET.Maths;

namespace VirtualPathCore.Models.Plant;

/// <summary>
/// Placement of a station (or station-relative equipment) in millimetres / degrees.
/// Follows Scenario v1: right-handed, Y-up, <c>pos = [x, y, z]</c>, <c>rotY</c> counter-clockwise
/// seen from above, footprint size measured before <c>rotY</c> is applied.
/// </summary>
public sealed class StationTransform
{
    /// <summary>Position in millimetres; Y is the base elevation (floor = 0).</summary>
    [JsonConverter(typeof(Vector3DJsonConverter))]
    public Vector3D<float> Pos { get; set; } = Vector3D<float>.Zero;

    /// <summary>Rotation around +Y in degrees, counter-clockwise seen from above.</summary>
    public float RotY { get; set; }

    /// <summary>Uniform scale factor, default 1.</summary>
    public float Scale { get; set; } = 1f;

    [JsonIgnore] public float X { get => Pos.X; set => Pos = new Vector3D<float>(value, Pos.Y, Pos.Z); }
    [JsonIgnore] public float Y { get => Pos.Y; set => Pos = new Vector3D<float>(Pos.X, value, Pos.Z); }
    [JsonIgnore] public float Z { get => Pos.Z; set => Pos = new Vector3D<float>(Pos.X, Pos.Y, value); }

    /// <summary>Alias for <see cref="Pos"/> (position vector in millimetres).</summary>
    [JsonIgnore] public Vector3D<float> Position { get => Pos; set => Pos = value; }

    /// <summary>Alias for <see cref="RotY"/> (rotation around +Y in degrees).</summary>
    [JsonIgnore] public float RotationY { get => RotY; set => RotY = value; }

    public static StationTransform At(float x, float y, float z, float rotY = 0f, float scale = 1f) => new()
    {
        Pos = new Vector3D<float>(x, y, z),
        RotY = rotY,
        Scale = scale
    };

    public StationTransform Clone() => new() { Pos = Pos, RotY = RotY, Scale = Scale };
}

/// <summary>Station footprint on the floor plane: <c>size = [width (X), depth (Z)]</c> plus required clearance, in millimetres.</summary>
public sealed class StationFootprint
{
    public const float DefaultWidth = 1000f;
    public const float DefaultDepth = 1000f;

    /// <summary><c>[width (X), depth (Z)]</c> in millimetres before rotation.</summary>
    [JsonConverter(typeof(Vector2DJsonConverter))]
    public Vector2D<float> Size { get; set; } = new(DefaultWidth, DefaultDepth);

    /// <summary>Minimum required free gap around the footprint in millimetres.</summary>
    public float Clearance { get; set; }

    [JsonIgnore] public float Width { get => Size.X; set => Size = new Vector2D<float>(value, Size.Y); }
    [JsonIgnore] public float Depth { get => Size.Y; set => Size = new Vector2D<float>(Size.X, value); }

    public static StationFootprint Create(float width, float depth, float clearance = 0f) => new()
    {
        Size = new Vector2D<float>(width, depth),
        Clearance = clearance
    };

    public StationFootprint Clone() => new() { Size = Size, Clearance = Clearance };
}

/// <summary>A station (equipment instance) inside a plant line.</summary>
public sealed class PlantStation
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Equipment library reference, e.g. <c>eq.cnc.vmc850@1.2.0</c>.</summary>
    public string ModelId { get; set; } = "";

    public StationTransform Transform { get; set; } = new();
    public StationFootprint Footprint { get; set; } = new();

    /// <summary>Optional minimal process description (cycle time distribution, failures, scrap).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StationProcess? Process { get; set; }

    /// <summary>Optional inbound / outbound buffer capacities.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StationBuffer? Buffer { get; set; }

    public List<string> Tags { get; set; } = new();

    /// <summary>Optional child equipment instances placed relative to this station (grippers, fences, cabinets, ...).</summary>
    public List<PlantEquipment> Equipment { get; set; } = new();

    public PlantStation Clone()
    {
        var clone = new PlantStation
        {
            Id = Id,
            Name = Name,
            ModelId = ModelId,
            Transform = (Transform ?? new StationTransform()).Clone(),
            Footprint = (Footprint ?? new StationFootprint()).Clone(),
            Process = Process?.Clone(),
            Buffer = Buffer?.Clone(),
            Tags = new List<string>(Tags ?? new List<string>())
        };
        foreach (var equipment in Equipment ?? new List<PlantEquipment>())
            clone.Equipment.Add(equipment.Clone());
        return clone;
    }
}

/// <summary>Child equipment instance attached to a station (transform is relative to the parent station).</summary>
public sealed class PlantEquipment
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";

    /// <summary>Equipment library reference, e.g. <c>eq.sensor.post@1.0.0</c>.</summary>
    public string ModelId { get; set; } = "";

    public StationTransform Transform { get; set; } = new();
    public List<string> Tags { get; set; } = new();

    public PlantEquipment Clone() => new()
    {
        Id = Id,
        Name = Name,
        ModelId = ModelId,
        Transform = (Transform ?? new StationTransform()).Clone(),
        Tags = new List<string>(Tags ?? new List<string>())
    };
}

/// <summary>
/// Processing descriptor matching Scenario v1 <c>process</c>: a cycle-time distribution in seconds plus
/// optional changeover / failure / scrap parameters. Null optional fields are omitted from JSON.
/// </summary>
public sealed class StationProcess
{
    /// <summary>Processing time distribution in seconds. Required whenever a process is present.</summary>
    public ProcessTimeDistribution? CycleTime { get; set; }

    /// <summary>Changeover / setup time in seconds per product change.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Setup { get; set; }

    /// <summary>Mean time between failures in seconds (&gt; 0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Mtbf { get; set; }

    /// <summary>Mean time to repair in seconds (&ge; 0).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? Mttr { get; set; }

    /// <summary>Scrap fraction in [0, 1].</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? ScrapRate { get; set; }

    /// <summary>Validate field ranges and the cycle-time distribution; returns null when valid.</summary>
    public string? Validate()
    {
        if (CycleTime == null) return "cycleTime is required.";
        string? distError = CycleTime.Validate();
        if (distError != null) return "cycleTime: " + distError;
        if (Setup is double setup && (!double.IsFinite(setup) || setup < 0)) return "setup must be a finite number >= 0.";
        if (Mtbf is double mtbf && (!double.IsFinite(mtbf) || mtbf <= 0)) return "mtbf must be a finite number > 0.";
        if (Mttr is double mttr && (!double.IsFinite(mttr) || mttr < 0)) return "mttr must be a finite number >= 0.";
        if (ScrapRate is double scrap && (!double.IsFinite(scrap) || scrap < 0 || scrap > 1)) return "scrapRate must be within [0, 1].";
        return null;
    }

    public StationProcess Clone() => new()
    {
        CycleTime = CycleTime?.Clone(),
        Setup = Setup,
        Mtbf = Mtbf,
        Mttr = Mttr,
        ScrapRate = ScrapRate
    };
}

/// <summary>
/// Cycle-time distribution descriptor matching Scenario v1: one of <c>constant</c>, <c>uniform</c>,
/// <c>triangular</c>, <c>normal</c>, <c>lognormal</c>, <c>exponential</c> or <c>empirical</c>.
/// Only the fields belonging to <see cref="Dist"/> are populated; the rest stay null and are not serialized.
/// </summary>
public sealed class ProcessTimeDistribution
{
    public const string ConstantDist = "constant";
    public const string UniformDist = "uniform";
    public const string TriangularDist = "triangular";
    public const string NormalDist = "normal";
    public const string LogNormalDist = "lognormal";
    public const string ExponentialDist = "exponential";
    public const string EmpiricalDist = "empirical";

    public string Dist { get; set; } = ConstantDist;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Value { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Min { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Max { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Mode { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Mean { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? StdDev { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Mu { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? Sigma { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public List<double>? Samples { get; set; }

    public static ProcessTimeDistribution Constant(double value) => new() { Dist = ConstantDist, Value = value };

    public static ProcessTimeDistribution Uniform(double min, double max) => new() { Dist = UniformDist, Min = min, Max = max };

    public static ProcessTimeDistribution Triangular(double min, double mode, double max) => new() { Dist = TriangularDist, Min = min, Mode = mode, Max = max };

    public static ProcessTimeDistribution Normal(double mean, double stdDev, double? min = null, double? max = null) => new()
    {
        Dist = NormalDist,
        Mean = mean,
        StdDev = stdDev,
        Min = min,
        Max = max
    };

    public static ProcessTimeDistribution LogNormal(double mu, double sigma) => new() { Dist = LogNormalDist, Mu = mu, Sigma = sigma };

    public static ProcessTimeDistribution Exponential(double mean) => new() { Dist = ExponentialDist, Mean = mean };

    public static ProcessTimeDistribution Empirical(params double[] samples) => new() { Dist = EmpiricalDist, Samples = new List<double>(samples ?? Array.Empty<double>()) };

    /// <summary>Check that the fields required for <see cref="Dist"/> are present and valid; returns null when valid.</summary>
    public string? Validate()
    {
        string dist = Dist ?? "";
        switch (dist)
        {
            case ConstantDist:
                string? err = Require(Value, "value", nonNegative: true);
                if (err != null) return err;
                return NoExtras(dist, ("min", Min), ("max", Max), ("mode", Mode), ("mean", Mean), ("stdDev", StdDev), ("mu", Mu), ("sigma", Sigma), ("samples", Samples));

            case UniformDist:
                err = Require(Min, "min", nonNegative: true);
                if (err != null) return err;
                err = Require(Max, "max", nonNegative: true);
                if (err != null) return err;
                if (Min > Max) return "min must be <= max.";
                return NoExtras(dist, ("value", Value), ("mode", Mode), ("mean", Mean), ("stdDev", StdDev), ("mu", Mu), ("sigma", Sigma), ("samples", Samples));

            case TriangularDist:
                err = Require(Min, "min", nonNegative: true);
                if (err != null) return err;
                err = Require(Mode, "mode", nonNegative: true);
                if (err != null) return err;
                err = Require(Max, "max", nonNegative: true);
                if (err != null) return err;
                if (Min > Mode || Mode > Max) return "min must be <= mode <= max.";
                return NoExtras(dist, ("value", Value), ("mean", Mean), ("stdDev", StdDev), ("mu", Mu), ("sigma", Sigma), ("samples", Samples));

            case NormalDist:
                err = Require(Mean, "mean", nonNegative: true);
                if (err != null) return err;
                err = Require(StdDev, "stdDev", nonNegative: false);
                if (err != null) return err;
                if (Min is double min && (!double.IsFinite(min) || min < 0)) return "min must be a finite number >= 0.";
                if (Max is double max && (!double.IsFinite(max) || max < 0)) return "max must be a finite number >= 0.";
                if (Min is double lo && Max is double hi && lo > hi) return "min must be <= max.";
                return NoExtras(dist, ("value", Value), ("mode", Mode), ("mu", Mu), ("sigma", Sigma), ("samples", Samples));

            case LogNormalDist:
                if (Mu is not double mu || !double.IsFinite(mu)) return "mu must be a finite number.";
                err = Require(Sigma, "sigma", nonNegative: false);
                if (err != null) return err;
                return NoExtras(dist, ("value", Value), ("min", Min), ("max", Max), ("mode", Mode), ("mean", Mean), ("stdDev", StdDev), ("samples", Samples));

            case ExponentialDist:
                err = Require(Mean, "mean", nonNegative: false);
                if (err != null) return err;
                return NoExtras(dist, ("value", Value), ("min", Min), ("max", Max), ("mode", Mode), ("stdDev", StdDev), ("mu", Mu), ("sigma", Sigma), ("samples", Samples));

            case EmpiricalDist:
                if (Samples == null || Samples.Count == 0) return "samples must contain at least one number.";
                foreach (double sample in Samples)
                {
                    if (!double.IsFinite(sample) || sample < 0) return "samples must be finite numbers >= 0.";
                }
                return NoExtras(dist, ("value", Value), ("min", Min), ("max", Max), ("mode", Mode), ("mean", Mean), ("stdDev", StdDev), ("mu", Mu), ("sigma", Sigma));

            default:
                return $"unknown distribution '{Dist}'. Expected constant, uniform, triangular, normal, lognormal, exponential or empirical.";
        }
    }

    public ProcessTimeDistribution Clone() => new()
    {
        Dist = Dist,
        Value = Value,
        Min = Min,
        Max = Max,
        Mode = Mode,
        Mean = Mean,
        StdDev = StdDev,
        Mu = Mu,
        Sigma = Sigma,
        Samples = Samples == null ? null : new List<double>(Samples)
    };

    private static string? Require(double? value, string name, bool nonNegative)
    {
        if (value is not double v) return $"{name} is required.";
        if (!double.IsFinite(v)) return $"{name} must be a finite number.";
        if (nonNegative ? v < 0 : v <= 0) return nonNegative ? $"{name} must be >= 0." : $"{name} must be > 0.";
        return null;
    }

    private static string? NoExtras(string dist, params (string Name, object? Value)[] fields)
    {
        foreach (var (name, value) in fields)
        {
            if (value != null) return $"{name} is not allowed for distribution '{dist}'.";
        }
        return null;
    }
}

/// <summary>Optional inbound / outbound buffers of a station.</summary>
public sealed class StationBuffer
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BufferCapacity? In { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public BufferCapacity? Out { get; set; }

    public StationBuffer Clone() => new() { In = In?.Clone(), Out = Out?.Clone() };
}

/// <summary>Buffer slot count (Scenario v1 <c>buffer.in.capacity</c> / <c>buffer.out.capacity</c>).</summary>
public sealed class BufferCapacity
{
    public int Capacity { get; set; }

    public BufferCapacity Clone() => new() { Capacity = Capacity };
}
