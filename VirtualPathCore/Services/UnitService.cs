using System;
using System.Globalization;

namespace VirtualPathCore.Services;

/// <summary>
/// Display/input unit for lengths. The scene stores lengths in metres; the UI can show
/// them in millimetres (default, CAD-friendly) or metres. All CAD read-outs (inspect
/// dimensions, measurements, array spacing, STL import scale) go through this service.
/// </summary>
public static class UnitService
{
    public const string Millimeters = "mm";
    public const string Meters = "m";

    public static string Unit { get; private set; } = Millimeters;

    /// <summary>Raised after <see cref="SetUnit"/> changed the active unit.</summary>
    public static event Action? Changed;

    /// <summary>Multiplier applied to metre values to obtain display values.</summary>
    public static float Scale => Unit == Millimeters ? 1000f : 1f;

    public static void SetUnit(string? unit)
    {
        string normalized = string.Equals(unit, Meters, StringComparison.OrdinalIgnoreCase) ? Meters : Millimeters;
        if (normalized == Unit) return;
        Unit = normalized;
        Changed?.Invoke();
    }

    public static float ToDisplay(float meters) => meters * Scale;

    public static float FromDisplay(float display) => display / Scale;

    /// <summary>Format a length given in metres with the current unit suffix, e.g. "250 mm".</summary>
    public static string Format(float meters, string format = "0.##")
        => ToDisplay(meters).ToString(format, CultureInfo.InvariantCulture) + " " + Unit;

    /// <summary>Format a length given in metres without the unit suffix.</summary>
    public static string FormatValue(float meters, string format = "0.##")
        => ToDisplay(meters).ToString(format, CultureInfo.InvariantCulture);
}
