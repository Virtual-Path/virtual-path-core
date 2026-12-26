using System;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Services;

namespace VirtualPathCore.ViewModels;

/// <summary>Row shown in the equipment library browser (name, category, footprint and placeholder badge).</summary>
public sealed class LibraryModelItem
{
    public LibraryModelItem(EquipmentModelDefinition model)
    {
        Model = model ?? throw new ArgumentNullException(nameof(model));
    }

    public EquipmentModelDefinition Model { get; }

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string Category => Model.Category;

    /// <summary>Width × depth × height and clearance in millimetres.</summary>
    public string FootprintText => LocalizationText.Format(
        "PlantLibraryFootprintFormat",
        "{0:0} × {1:0} × {2:0} mm · clearance {3:0} mm",
        Model.Footprint?.Width ?? 0f,
        Model.Footprint?.Depth ?? 0f,
        Model.Footprint?.Height ?? 0f,
        Model.Clearance);

    public string Subtitle => $"{Category} · {FootprintText}";

    /// <summary>
    /// True for documented placeholder sources: registered <see cref="BuiltinEquipmentSources"/> placeholders and
    /// any source starting with <c>builtin:placeholder/</c>.
    /// </summary>
    public static bool IsPlaceholderSource(string? source) => PlantSceneBuilder.IsPlaceholderSource(source);

    /// <summary>True for documented placeholder sources (<c>builtin:placeholder/...</c>); such models render as amber placeholders.</summary>
    public bool IsPlaceholder => IsPlaceholderSource(Model.Source);

    public bool IsResolved => !IsPlaceholder;

    public string BadgeText => LocalizationText.Get("PlantLibraryPlaceholderBadge", "Placeholder");

    public string Tooltip => string.IsNullOrWhiteSpace(Model.Description) ? Model.Id : $"{Model.Id}\n{Model.Description}";

    public override string ToString() => Name;
}
