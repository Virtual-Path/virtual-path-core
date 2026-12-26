using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace VirtualPathCore.Models.Equipment;

/// <summary>Helpers for classifying and resolving equipment <c>source</c> strings.</summary>
public static class EquipmentSources
{
    public const string BuiltinPrefix = "builtin:";

    /// <summary>True for documented procedural references (<c>builtin:part/roller</c>, <c>builtin:scene/palletizing</c>, <c>builtin:equip/cnc-lathe</c>, <c>builtin:placeholder/...</c>).</summary>
    public static bool IsBuiltin(string? source)
        => source != null && source.StartsWith(BuiltinPrefix, StringComparison.Ordinal);

    /// <summary>True when the source is a file path relative to the manifest directory.</summary>
    public static bool IsPathBased(string? source)
        => !string.IsNullOrWhiteSpace(source) && !IsBuiltin(source);

    /// <summary>
    /// True when <paramref name="path"/> is a safe relative path: no URI scheme, no drive/root,
    /// no <c>..</c> segments (so a manifest cannot escape its own directory).
    /// </summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        if (path.Contains("://", StringComparison.Ordinal)) return false;
        if (path.Contains(':')) return false;
        if (path.StartsWith("/", StringComparison.Ordinal) || path.StartsWith("\\", StringComparison.Ordinal)) return false;
        if (Path.IsPathRooted(path) || Path.IsPathFullyQualified(path)) return false;

        string[] parts = path.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return false;
        foreach (string part in parts)
        {
            if (part == ".." || part == ".") return false;
        }
        return true;
    }

    /// <summary>Resolve a manifest-relative path against <paramref name="baseDirectory"/>.</summary>
    public static string ResolvePath(string relativePath, string baseDirectory)
    {
        string normalized = relativePath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        return Path.GetFullPath(Path.Combine(baseDirectory, normalized));
    }

    public static bool IsSupportedModelFile(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string extension = Path.GetExtension(path);
        return extension.Equals(".glb", StringComparison.OrdinalIgnoreCase)
            || extension.Equals(".gltf", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lowercase 64-character SHA-256 hex string check.</summary>
    public static bool IsValidSha256Hex(string? value)
        => value != null && value.Length == 64 && value.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f'));
}

/// <summary>Thrown when an equipment library manifest (or a candidate model) fails validation.</summary>
public sealed class EquipmentLibraryValidationException : Exception
{
    public IReadOnlyList<ValidationIssue> Issues { get; }

    public EquipmentLibraryValidationException(IReadOnlyList<ValidationIssue> issues)
        : base("Equipment library validation failed: " + string.Join("; ", (issues ?? Array.Empty<ValidationIssue>()).Select(i => $"{(string.IsNullOrEmpty(i.Path) ? "(root)" : i.Path)}: {i.Message}")))
    {
        Issues = issues ?? Array.Empty<ValidationIssue>();
    }
}
