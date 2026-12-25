using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace VirtualPathCore.Models.Equipment;

/// <summary>
/// Parsing and validation helpers for equipment model identifiers such as
/// <c>eq.cnc.vmc850@1.2.0</c> (base id + optional <c>@major.minor.patch</c> version).
/// Matches the <c>modelId</c> pattern of the Scenario v1 contract.
/// </summary>
public static class EquipmentModelId
{
    public const int MaxLength = 128;
    public const char VersionSeparator = '@';

    private static readonly Regex BaseIdPattern = new(
        @"^[A-Za-z0-9][A-Za-z0-9_.-]*$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex VersionPattern = new(
        @"^[0-9]+\.[0-9]+\.[0-9]+$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    /// <summary>Base id without a version suffix: starts alphanumeric, then letters, digits, <c>_ . -</c>.</summary>
    public static bool IsValidBaseId(string? baseId)
        => !string.IsNullOrEmpty(baseId) && baseId.Length <= MaxLength && BaseIdPattern.IsMatch(baseId);

    /// <summary>Strict three-part semantic version <c>major.minor.patch</c> (numeric only).</summary>
    public static bool IsValidVersion(string? version)
        => !string.IsNullOrEmpty(version) && version.Length <= MaxLength && VersionPattern.IsMatch(version);

    /// <summary>True when <paramref name="id"/> is a valid base id, optionally followed by <c>@major.minor.patch</c>.</summary>
    public static bool IsValid(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength) return false;
        return TryParse(id, out _, out _);
    }

    /// <summary>True when <paramref name="id"/> carries an explicit <c>@major.minor.patch</c> suffix.</summary>
    public static bool IsVersioned(string? id) => TryParse(id, out _, out var version) && version != null;

    /// <summary>Split <paramref name="id"/> into its base id and optional version suffix.</summary>
    public static bool TryParse(string? id, out string baseId, out string? version)
    {
        baseId = "";
        version = null;
        if (string.IsNullOrEmpty(id) || id.Length > MaxLength) return false;

        int at = id.LastIndexOf(VersionSeparator);
        if (at < 0)
        {
            if (!IsValidBaseId(id)) return false;
            baseId = id;
            return true;
        }

        string candidateBase = id.Substring(0, at);
        string candidateVersion = id.Substring(at + 1);
        if (!IsValidBaseId(candidateBase) || !IsValidVersion(candidateVersion)) return false;
        baseId = candidateBase;
        version = candidateVersion;
        return true;
    }

    /// <summary>Combine a base id and version into the canonical <c>base@version</c> form.</summary>
    public static string Format(string baseId, string version)
    {
        if (!IsValidBaseId(baseId)) throw new ArgumentException($"Invalid equipment model base id '{baseId}'.", nameof(baseId));
        if (!IsValidVersion(version)) throw new ArgumentException($"Invalid equipment model version '{version}'.", nameof(version));
        string combined = baseId + VersionSeparator + version;
        if (combined.Length > MaxLength) throw new ArgumentException("Equipment model id is too long.", nameof(baseId));
        return combined;
    }

    public static bool TryParseVersion(string? version, out int major, out int minor, out int patch)
    {
        major = minor = patch = 0;
        if (!IsValidVersion(version)) return false;
        var parts = version!.Split('.');
        return int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out major)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor)
            && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out patch);
    }

    public static (int Major, int Minor, int Patch) ParseVersion(string? version)
    {
        if (!TryParseVersion(version, out int major, out int minor, out int patch))
            throw new FormatException($"Invalid equipment model version '{version}'. Expected major.minor.patch.");
        return (major, minor, patch);
    }

    /// <summary>Compare two <c>major.minor.patch</c> versions; valid versions sort after invalid ones.</summary>
    public static int CompareVersions(string? left, string? right)
    {
        bool leftOk = TryParseVersion(left, out int lMajor, out int lMinor, out int lPatch);
        bool rightOk = TryParseVersion(right, out int rMajor, out int rMinor, out int rPatch);
        if (!leftOk || !rightOk) return leftOk.CompareTo(rightOk);
        int cmp = lMajor.CompareTo(rMajor);
        if (cmp != 0) return cmp;
        cmp = lMinor.CompareTo(rMinor);
        return cmp != 0 ? cmp : lPatch.CompareTo(rPatch);
    }
}

/// <summary>Which component of a <c>major.minor.patch</c> version to increment.</summary>
public enum EquipmentVersionBump
{
    Major,
    Minor,
    Patch
}

public static class EquipmentVersioning
{
    /// <summary>Increment <paramref name="version"/> according to <paramref name="bump"/> (minor and patch reset below the bumped part).</summary>
    public static string Bump(string? version, EquipmentVersionBump bump)
    {
        var (major, minor, patch) = EquipmentModelId.ParseVersion(version);
        return bump switch
        {
            EquipmentVersionBump.Major => FormattableString.Invariant($"{major + 1}.0.0"),
            EquipmentVersionBump.Minor => FormattableString.Invariant($"{major}.{minor + 1}.0"),
            EquipmentVersionBump.Patch => FormattableString.Invariant($"{major}.{minor}.{patch + 1}"),
            _ => throw new ArgumentOutOfRangeException(nameof(bump), bump, "Unknown version bump kind.")
        };
    }
}
