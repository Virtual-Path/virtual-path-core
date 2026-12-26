using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.ViewModels;

/// <summary>Numeric station fields edited from the station inspector.</summary>
public enum StationField
{
    PosX,
    PosY,
    PosZ,
    RotY,
    Width,
    Depth,
    Clearance
}

/// <summary>Numeric cycle-time parameters edited from the station inspector (only the fields of the active distribution are used).</summary>
public enum StationCycleField
{
    Value,
    Min,
    Max,
    Mode,
    Mean,
    StdDev,
    Mu,
    Sigma
}

/// <summary>Optional numeric process parameters edited from the station inspector.</summary>
public enum StationProcessField
{
    Setup,
    Mtbf,
    Mttr
}

/// <summary>
/// Facade for the station inspector. Properties read and write the live <see cref="PlantStation"/> through
/// <see cref="PlantEditorViewModel"/> so every edit is validated, merged into the undo stack and mirrored in
/// the plant tree. A fresh instance is created whenever the selected station changes; edits sent to an
/// instance that is no longer current are ignored.
/// </summary>
public sealed class StationInspectorViewModel : ObservableObject
{
    private static readonly string[] DistributionTypes =
    {
        ProcessTimeDistribution.ConstantDist,
        ProcessTimeDistribution.UniformDist,
        ProcessTimeDistribution.TriangularDist,
        ProcessTimeDistribution.NormalDist,
        ProcessTimeDistribution.LogNormalDist,
        ProcessTimeDistribution.ExponentialDist,
        ProcessTimeDistribution.EmpiricalDist
    };

    private readonly PlantEditorViewModel _editor;
    private string _error = "";

    public StationInspectorViewModel(PlantEditorViewModel editor, PlantStation station, IEnumerable<string> modelIdOptions)
    {
        _editor = editor;
        Station = station;
        StationId = station.Id;
        ModelIdOptions = new ObservableCollection<string>(modelIdOptions);
    }

    public PlantStation Station { get; }

    public string StationId { get; }

    /// <summary>Library model ids (plus the current id when it is not in the library) offered by the model picker.</summary>
    public ObservableCollection<string> ModelIdOptions { get; }

    /// <summary>Cycle-time distribution identifiers accepted by the Scenario v1 process block.</summary>
    public IReadOnlyList<string> CycleTimeDistOptions => DistributionTypes;

    /// <summary>True for the seven distribution identifiers supported by <see cref="ProcessTimeDistribution"/>.</summary>
    public static bool IsKnownDistribution(string? dist)
        => dist != null && Array.IndexOf(DistributionTypes, dist) >= 0;

    /// <summary>True when the parameter is part of the given distribution (other parameters stay null and are never serialized).</summary>
    public static bool FieldAppliesTo(string? dist, StationCycleField field) => (dist, field) switch
    {
        (ProcessTimeDistribution.ConstantDist, StationCycleField.Value) => true,
        (ProcessTimeDistribution.UniformDist, StationCycleField.Min or StationCycleField.Max) => true,
        (ProcessTimeDistribution.TriangularDist, StationCycleField.Min or StationCycleField.Max or StationCycleField.Mode) => true,
        (ProcessTimeDistribution.NormalDist, StationCycleField.Mean or StationCycleField.StdDev) => true,
        (ProcessTimeDistribution.LogNormalDist, StationCycleField.Mu or StationCycleField.Sigma) => true,
        (ProcessTimeDistribution.ExponentialDist, StationCycleField.Mean) => true,
        _ => false
    };

    /// <summary>Fallback displayed when the selected distribution has no stored value for a parameter yet.</summary>
    public static float DefaultCycleNumber(string? dist, StationCycleField field) => field switch
    {
        StationCycleField.StdDev => 1f,
        StationCycleField.Sigma => 1f,
        StationCycleField.Mean when dist == ProcessTimeDistribution.ExponentialDist => 1f,
        _ => 0f
    };

    public string Name
    {
        get => Station.Name;
        set => _editor.CommitStationName(this, value);
    }

    public string ModelId
    {
        get => Station.ModelId;
        set => _editor.CommitStationModelId(this, value);
    }

    public float PosX
    {
        get => Station.Transform.X;
        set => _editor.CommitStationNumber(this, StationField.PosX, value);
    }

    public float PosY
    {
        get => Station.Transform.Y;
        set => _editor.CommitStationNumber(this, StationField.PosY, value);
    }

    public float PosZ
    {
        get => Station.Transform.Z;
        set => _editor.CommitStationNumber(this, StationField.PosZ, value);
    }

    public float RotY
    {
        get => Station.Transform.RotY;
        set => _editor.CommitStationNumber(this, StationField.RotY, value);
    }

    public float Width
    {
        get => Station.Footprint.Width;
        set => _editor.CommitStationNumber(this, StationField.Width, value);
    }

    public float Depth
    {
        get => Station.Footprint.Depth;
        set => _editor.CommitStationNumber(this, StationField.Depth, value);
    }

    public float Clearance
    {
        get => Station.Footprint.Clearance;
        set => _editor.CommitStationNumber(this, StationField.Clearance, value);
    }

    // ---------- process: cycle-time distribution ----------

    /// <summary>Active distribution identifier (<c>constant</c> when the station has no process yet).</summary>
    public string CycleTimeDist
    {
        get => Station.Process?.CycleTime?.Dist ?? ProcessTimeDistribution.ConstantDist;
        set => _editor.CommitCycleTimeDist(this, value);
    }

    public float CycleValue
    {
        get => CycleNumber(StationCycleField.Value);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Value, value);
    }

    public float CycleMin
    {
        get => CycleNumber(StationCycleField.Min);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Min, value);
    }

    public float CycleMax
    {
        get => CycleNumber(StationCycleField.Max);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Max, value);
    }

    public float CycleMode
    {
        get => CycleNumber(StationCycleField.Mode);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Mode, value);
    }

    public float CycleMean
    {
        get => CycleNumber(StationCycleField.Mean);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Mean, value);
    }

    public float CycleStdDev
    {
        get => CycleNumber(StationCycleField.StdDev);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.StdDev, value);
    }

    public float CycleMu
    {
        get => CycleNumber(StationCycleField.Mu);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Mu, value);
    }

    public float CycleSigma
    {
        get => CycleNumber(StationCycleField.Sigma);
        set => _editor.CommitCycleTimeParameter(this, StationCycleField.Sigma, value);
    }

    /// <summary>Comma-separated sample values for the <c>empirical</c> distribution (seconds).</summary>
    public string CycleSamples
    {
        get
        {
            var cycle = Station.Process?.CycleTime;
            if (cycle?.Dist != ProcessTimeDistribution.EmpiricalDist || cycle.Samples == null || cycle.Samples.Count == 0)
                return "";
            return string.Join(", ", cycle.Samples.Select(v => v.ToString("0.######", CultureInfo.InvariantCulture)));
        }
        set => _editor.CommitCycleTimeSamples(this, value);
    }

    public bool ShowCycleValue => Dist == ProcessTimeDistribution.ConstantDist || Dist == "";
    public bool ShowCycleMin => Dist is ProcessTimeDistribution.UniformDist or ProcessTimeDistribution.TriangularDist;
    public bool ShowCycleMax => ShowCycleMin;
    public bool ShowCycleMode => Dist == ProcessTimeDistribution.TriangularDist;
    public bool ShowCycleMean => Dist is ProcessTimeDistribution.NormalDist or ProcessTimeDistribution.ExponentialDist;
    public bool ShowCycleStdDev => Dist == ProcessTimeDistribution.NormalDist;
    public bool ShowCycleMu => Dist == ProcessTimeDistribution.LogNormalDist;
    public bool ShowCycleSigma => Dist == ProcessTimeDistribution.LogNormalDist;
    public bool ShowCycleSamples => Dist == ProcessTimeDistribution.EmpiricalDist;

    private string Dist => Station.Process?.CycleTime?.Dist ?? "";

    private float CycleNumber(StationCycleField field)
    {
        var cycle = Station.Process?.CycleTime;
        double? value = field switch
        {
            StationCycleField.Value => cycle?.Value,
            StationCycleField.Min => cycle?.Min,
            StationCycleField.Max => cycle?.Max,
            StationCycleField.Mode => cycle?.Mode,
            StationCycleField.Mean => cycle?.Mean,
            StationCycleField.StdDev => cycle?.StdDev,
            StationCycleField.Mu => cycle?.Mu,
            StationCycleField.Sigma => cycle?.Sigma,
            _ => null
        };
        if (value is double stored) return (float)stored;
        string dist = string.IsNullOrEmpty(Dist) ? ProcessTimeDistribution.ConstantDist : Dist;
        return DefaultCycleNumber(dist, field);
    }

    // ---------- process: setup / reliability / scrap ----------

    /// <summary>Setup (changeover) time in seconds; empty text clears the optional value.</summary>
    public string SetupText
    {
        get => FormatOptional(Station.Process?.Setup);
        set => _editor.CommitStationProcessValue(this, StationProcessField.Setup, value);
    }

    /// <summary>Mean time between failures in seconds; empty text clears the optional value.</summary>
    public string MtbfText
    {
        get => FormatOptional(Station.Process?.Mtbf);
        set => _editor.CommitStationProcessValue(this, StationProcessField.Mtbf, value);
    }

    /// <summary>Mean time to repair in seconds; empty text clears the optional value.</summary>
    public string MttrText
    {
        get => FormatOptional(Station.Process?.Mttr);
        set => _editor.CommitStationProcessValue(this, StationProcessField.Mttr, value);
    }

    /// <summary>Scrap fraction in [0, 1].</summary>
    public float ScrapRate
    {
        get => (float)(Station.Process?.ScrapRate ?? 0d);
        set => _editor.CommitStationScrapRate(this, value);
    }

    // ---------- buffer capacities ----------

    /// <summary>Inbound buffer slot count; empty text removes the inbound buffer.</summary>
    public string BufferInText
    {
        get => Station.Buffer?.In?.Capacity.ToString(CultureInfo.InvariantCulture) ?? "";
        set => _editor.CommitStationBufferCapacity(this, inbound: true, value);
    }

    /// <summary>Outbound buffer slot count; empty text removes the outbound buffer.</summary>
    public string BufferOutText
    {
        get => Station.Buffer?.Out?.Capacity.ToString(CultureInfo.InvariantCulture) ?? "";
        set => _editor.CommitStationBufferCapacity(this, inbound: false, value);
    }

    /// <summary>Last validation error (localized); cleared by the next successful edit or selection change.</summary>
    public string Error
    {
        get => _error;
        private set
        {
            if (SetProperty(ref _error, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool HasError => !string.IsNullOrEmpty(_error);

    public void SetError(string message) => Error = message ?? "";

    public void ClearError() => Error = "";

    /// <summary>Re-read every field from the live station (call after edits and validation failures).</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(StationId));
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(ModelId));
        OnPropertyChanged(nameof(PosX));
        OnPropertyChanged(nameof(PosY));
        OnPropertyChanged(nameof(PosZ));
        OnPropertyChanged(nameof(RotY));
        OnPropertyChanged(nameof(Width));
        OnPropertyChanged(nameof(Depth));
        OnPropertyChanged(nameof(Clearance));

        OnPropertyChanged(nameof(CycleTimeDist));
        OnPropertyChanged(nameof(CycleValue));
        OnPropertyChanged(nameof(CycleMin));
        OnPropertyChanged(nameof(CycleMax));
        OnPropertyChanged(nameof(CycleMode));
        OnPropertyChanged(nameof(CycleMean));
        OnPropertyChanged(nameof(CycleStdDev));
        OnPropertyChanged(nameof(CycleMu));
        OnPropertyChanged(nameof(CycleSigma));
        OnPropertyChanged(nameof(CycleSamples));
        OnPropertyChanged(nameof(ShowCycleValue));
        OnPropertyChanged(nameof(ShowCycleMin));
        OnPropertyChanged(nameof(ShowCycleMax));
        OnPropertyChanged(nameof(ShowCycleMode));
        OnPropertyChanged(nameof(ShowCycleMean));
        OnPropertyChanged(nameof(ShowCycleStdDev));
        OnPropertyChanged(nameof(ShowCycleMu));
        OnPropertyChanged(nameof(ShowCycleSigma));
        OnPropertyChanged(nameof(ShowCycleSamples));
        OnPropertyChanged(nameof(SetupText));
        OnPropertyChanged(nameof(MtbfText));
        OnPropertyChanged(nameof(MttrText));
        OnPropertyChanged(nameof(ScrapRate));
        OnPropertyChanged(nameof(BufferInText));
        OnPropertyChanged(nameof(BufferOutText));
    }

    private static string FormatOptional(double? value)
        => value is double v && double.IsFinite(v) ? v.ToString("0.######", CultureInfo.InvariantCulture) : "";
}
