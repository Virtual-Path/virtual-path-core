using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace VirtualPathCore.Services.Cad;

/// <summary>Result of resolving the sidecar command and interpreter (before any process is started).</summary>
public sealed record CadSidecarAvailability
{
    public bool Available { get; init; }

    /// <summary>Resolved executable path (or command name found on PATH).</summary>
    public string? Executable { get; init; }

    /// <summary>Leading arguments that precede the converter CLI flags (e.g. <c>-m cad_convert</c>).</summary>
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    /// <summary>Directory that contains the <c>cad_convert</c> package, when located.</summary>
    public string? SidecarDirectory { get; init; }

    public string? WorkingDirectory { get; init; }

    /// <summary>True when the command came from <c>VP_CAD_CONVERT</c> / <see cref="CadSidecarOptions.SidecarCommand"/>.</summary>
    public bool FromCommandOverride { get; init; }

    /// <summary>True when the sidecar's own <c>.venv</c> interpreter is used.</summary>
    public bool UsesVenv { get; init; }

    /// <summary>Why the sidecar is unavailable (null when available).</summary>
    public string? Problem { get; init; }

    /// <summary>Remediation hint (null when available).</summary>
    public string? Hint { get; init; }

    public string CommandLine => Executable == null ? "" : (CadSidecarInvocation.Quote(Executable) + (Arguments.Count > 0 ? " " + string.Join(" ", Arguments) : ""));
}

/// <summary>Locates the <c>tools/cad-convert</c> sidecar directory and its Python interpreter.</summary>
public static class CadSidecarLocator
{
    public const string SidecarFolderName = "cad-convert";
    public const string PackageDirectoryName = "cad_convert";
    public const string PackageEntryFileName = "__main__.py";

    public static readonly string InstallHint =
        "Install the CAD sidecar (see docs/cad-import.md): create a venv in tools/cad-convert " +
        "(\"py -3 -m venv .venv\") and install its requirements (requirements.txt, plus optional " +
        "requirements-step.txt / requirements-ifc.txt), or set " + CadSidecarOptions.EnvSidecarCommand +
        " to a command prefix such as \"C:\\path\\to\\python.exe -m cad_convert\" (optionally " +
        CadSidecarOptions.EnvSidecarDirectory + " to the cad-convert directory).";

    /// <summary>True when <paramref name="directory"/> contains <c>cad_convert/__main__.py</c>.</summary>
    public static bool IsSidecarDirectory(string? directory)
    {
        if (string.IsNullOrWhiteSpace(directory))
            return false;
        try
        {
            return File.Exists(Path.Combine(directory, PackageDirectoryName, PackageEntryFileName));
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// Resolve the sidecar directory: an explicit directory, <c>VP_CAD_SIDECAR_DIR</c> (read through
    /// <paramref name="environmentReader"/> when supplied), or an upward search from the supplied
    /// roots (default: application base directory and current directory) for <c>tools/cad-convert</c>
    /// (or a directory that is itself the sidecar).
    /// </summary>
    public static string? ResolveSidecarDirectory(
        string? explicitDirectory = null,
        IEnumerable<string>? searchRoots = null,
        Func<string, string?>? environmentReader = null)
    {
        string? candidate = !string.IsNullOrWhiteSpace(explicitDirectory) ? explicitDirectory : null;
        if (candidate == null)
        {
            string? env = environmentReader != null
                ? environmentReader(CadSidecarOptions.EnvSidecarDirectory)
                : Environment.GetEnvironmentVariable(CadSidecarOptions.EnvSidecarDirectory);
            if (!string.IsNullOrWhiteSpace(env))
                candidate = env;
        }
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            try
            {
                string full = Path.GetFullPath(candidate!);
                return IsSidecarDirectory(full) ? full : null;
            }
            catch (Exception)
            {
                return null;
            }
        }

        IEnumerable<string> roots = searchRoots ?? new[] { AppContext.BaseDirectory, Environment.CurrentDirectory };
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in roots)
        {
            if (string.IsNullOrWhiteSpace(root))
                continue;
            DirectoryInfo? dir;
            try
            {
                dir = new DirectoryInfo(Path.GetFullPath(root));
            }
            catch (Exception)
            {
                continue;
            }
            for (int depth = 0; depth < 12 && dir != null; depth++, dir = dir.Parent)
            {
                if (!visited.Add(dir.FullName))
                    continue;
                if (IsSidecarDirectory(dir.FullName))
                    return dir.FullName;
                string nested = Path.Combine(dir.FullName, "tools", SidecarFolderName);
                if (IsSidecarDirectory(nested))
                    return nested;
            }
        }
        return null;
    }

    /// <summary>Path of the sidecar's virtual-environment Python interpreter, or null when no venv exists.</summary>
    public static string? FindVenvPython(string sidecarDirectory)
    {
        if (string.IsNullOrWhiteSpace(sidecarDirectory))
            return null;
        string[] relative =
        {
            Path.Combine(".venv", "Scripts", "python.exe"),
            Path.Combine(".venv", "bin", "python"),
            Path.Combine(".venv", "bin", "python3")
        };
        foreach (string rel in relative)
        {
            string candidate = Path.Combine(sidecarDirectory, rel);
            if (File.Exists(candidate))
                return Path.GetFullPath(candidate);
        }
        return null;
    }
}

/// <summary>Splits a command prefix string into executable and arguments, honouring double quotes.</summary>
public static class CadCommandLine
{
    public static IReadOnlyList<string> Split(string? commandLine)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(commandLine))
            return result;
        var current = new System.Text.StringBuilder();
        bool inQuotes = false;
        bool hasToken = false;
        foreach (char ch in commandLine!)
        {
            if (ch == '"')
            {
                inQuotes = !inQuotes;
                hasToken = true;
                continue;
            }
            if (char.IsWhiteSpace(ch) && !inQuotes)
            {
                if (hasToken)
                {
                    result.Add(current.ToString());
                    current.Clear();
                    hasToken = false;
                }
                continue;
            }
            current.Append(ch);
            hasToken = true;
        }
        if (hasToken)
            result.Add(current.ToString());
        return result;
    }
}

/// <summary>Finds an executable on PATH (appending PATHEXT-style suffixes on Windows).</summary>
public static class CadExecutableResolver
{
    public static string? Resolve(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable))
            return null;
        executable = executable.Trim();
        bool hasSeparator = executable.Contains('/') || executable.Contains('\\') || Path.IsPathRooted(executable);
        if (hasSeparator)
        {
            string full;
            try { full = Path.GetFullPath(executable); }
            catch (Exception) { return null; }
            if (File.Exists(full))
                return full;
            foreach (string suffix in CandidateSuffixes(executable))
            {
                if (File.Exists(full + suffix))
                    return full + suffix;
            }
            return null;
        }

        string pathVar = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (string rawDir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string dir = rawDir.Trim().Trim('"');
            if (dir.Length == 0)
                continue;
            foreach (string name in CandidateNames(executable))
            {
                try
                {
                    string candidate = Path.Combine(dir, name);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch (Exception)
                {
                    // Ignore malformed PATH entries.
                }
            }
        }
        return null;
    }

    private static IEnumerable<string> CandidateNames(string executable)
    {
        yield return executable;
        foreach (string suffix in CandidateSuffixes(executable))
            yield return executable + suffix;
    }

    private static IEnumerable<string> CandidateSuffixes(string executable)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            yield break;
        if (Path.HasExtension(executable))
            yield break;
        string pathext = Environment.GetEnvironmentVariable("PATHEXT") ?? ".COM;.EXE;.BAT;.CMD";
        foreach (string ext in pathext.Split(';', StringSplitOptions.RemoveEmptyEntries))
            yield return ext.Trim().ToLowerInvariant();
    }
}
