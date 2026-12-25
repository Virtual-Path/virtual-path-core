using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.ViewModels;

public enum PlantTreeNodeKind
{
    Plant,
    Zone,
    Line,
    Station,
    Equipment
}

/// <summary>
/// One row of the plant explorer tree (Plant → Zone → Line → Station → Equipment). Holds the underlying
/// model object so the editor can apply <see cref="PlantLayout"/> tree operations; rebuilt whenever the
/// plant structure changes (add, delete, undo/redo, project load, scenario import).
/// </summary>
public sealed partial class PlantTreeNode : ObservableObject
{
    public PlantTreeNode(PlantTreeNodeKind kind, string id, string name, object model, PlantTreeNode? parent = null)
    {
        Kind = kind;
        Id = id;
        _name = name;
        _detail = id;
        Model = model;
        Parent = parent;
    }

    public PlantTreeNodeKind Kind { get; }

    /// <summary>Stable node id (also the key used to restore selection after undo/redo).</summary>
    public string Id { get; }

    public object Model { get; }

    public PlantTreeNode? Parent { get; internal set; }

    public ObservableCollection<PlantTreeNode> Children { get; } = new();

    [ObservableProperty]
    private string _name;

    /// <summary>Muted secondary text shown at the end of the row (the node id).</summary>
    [ObservableProperty]
    private string _detail;

    [ObservableProperty]
    private string _tooltip = "";

    [ObservableProperty]
    private bool _isExpanded = true;

    public bool IsPlant => Kind == PlantTreeNodeKind.Plant;
    public bool IsZone => Kind == PlantTreeNodeKind.Zone;
    public bool IsLine => Kind == PlantTreeNodeKind.Line;
    public bool IsStation => Kind == PlantTreeNodeKind.Station;
    public bool IsEquipment => Kind == PlantTreeNodeKind.Equipment;

    public PlantLayout? Plant => Model as PlantLayout;
    public PlantZone? Zone => Model as PlantZone;
    public PlantLine? Line => Model as PlantLine;
    public PlantStation? Station => Model as PlantStation;
    public PlantEquipment? Equipment => Model as PlantEquipment;
}
