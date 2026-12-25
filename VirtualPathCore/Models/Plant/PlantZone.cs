using System.Collections.Generic;

namespace VirtualPathCore.Models.Plant;

/// <summary>A plant zone / area containing one or more production lines.</summary>
public sealed class PlantZone
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PlantLine> Lines { get; set; } = new();

    public PlantZone Clone()
    {
        var clone = new PlantZone { Id = Id, Name = Name, Lines = new List<PlantLine>() };
        if (Lines != null)
        {
            foreach (var line in Lines)
                if (line != null) clone.Lines.Add(line.Clone());
        }
        return clone;
    }
}

/// <summary>A production line inside a zone; owns the ordered station list.</summary>
public sealed class PlantLine
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<PlantStation> Stations { get; set; } = new();

    public PlantLine Clone()
    {
        var clone = new PlantLine { Id = Id, Name = Name, Stations = new List<PlantStation>() };
        if (Stations != null)
        {
            foreach (var station in Stations)
                if (station != null) clone.Stations.Add(station.Clone());
        }
        return clone;
    }
}
