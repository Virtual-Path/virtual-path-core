using System.Collections.Generic;
using System.Collections.ObjectModel;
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

/// <summary>
/// Facade for the station inspector. Properties read and write the live <see cref="PlantStation"/> through
/// <see cref="PlantEditorViewModel"/> so every edit is validated, merged into the undo stack and mirrored in
/// the plant tree. A fresh instance is created whenever the selected station changes; edits sent to an
/// instance that is no longer current are ignored.
/// </summary>
public sealed class StationInspectorViewModel : ObservableObject
{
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
    }
}
