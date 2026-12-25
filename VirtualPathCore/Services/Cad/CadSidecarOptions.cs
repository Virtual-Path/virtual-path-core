using System;
using System.IO;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// Configuration for <see cref="CadSidecarRunner"/> and <see cref="CadConversionService"/>.
/// Explicit properties take precedence over the matching environment variables, which take
/// precedence over automatic discovery.
/// </summary>
public sealed class CadSidecarOptions
{
    /// <summary>Environment variable holding a full sidecar command prefix, e.g. <c>C:\py\python.exe -m cad_convert</c>.</summary>
    public const string EnvSidecarCommand = "VP_CAD_CONVERT";

    /// <summary>Environment variable pointing at the directory that contains the <c>cad_convert</c> package.</summary>
    public const string EnvSidecarDirectory = "VP_CAD_SIDECAR_DIR";

    /// <summary>Environment variable overriding the Python interpreter (may include arguments, e.g. <c>py -3</c>).</summary>
    public const string EnvPython = "VP_CAD_PYTHON";

    /// <summary>Environment variable overriding the conversion cache directory.</summary>
    public const string EnvCacheDirectory = "VP_CAD_CACHE_DIR";

    /// <summary>
    /// Full sidecar command prefix (executable + leading arguments). When set, the sidecar is started
    /// with this prefix followed by the CLI arguments; <c>VP_CAD_CONVERT</c> is used when null.
    /// </summary>
    public string? SidecarCommand { get; set; }

    /// <summary>
    /// Directory containing <c>cad_convert/__main__.py</c> (the <c>tools/cad-convert</c> folder).
    /// When null, <c>VP_CAD_SIDECAR_DIR</c> and then an upward search from the application base
    /// directory and current directory are used.
    /// </summary>
    public string? SidecarDirectory { get; set; }

    /// <summary>
    /// Python interpreter used for <c>-m cad_convert</c> when <see cref="SidecarCommand"/> is not set.
    /// May contain leading arguments (<c>py -3</c>). When null, <c>VP_CAD_PYTHON</c>, then the
    /// sidecar's <c>.venv</c>, then <c>py -3</c> (Windows) / <c>python3</c> are tried.
    /// </summary>
    public string? PythonExecutable { get; set; }

    /// <summary>Cache root directory. When null, <c>VP_CAD_CACHE_DIR</c>, then <c>%LOCALAPPDATA%/VirtualPathCore/cad-cache</c>.</summary>
    public string? CacheDirectory { get; set; }

    /// <summary>When false, conversions always run and are written to a fresh temporary directory.</summary>
    public bool EnableCache { get; set; } = true;

    /// <summary>Tessellation / curve flattening tolerance in millimetres. Null uses the sidecar default (1.0).</summary>
    public double? Deflection { get; set; }

    /// <summary>Maximum sidecar run time. <see cref="TimeSpan.Zero"/> or negative disables the timeout.</summary>
    public TimeSpan Timeout { get; set; } = TimeSpan.FromMinutes(5);

    /// <summary>Default cache directory (<c>%LOCALAPPDATA%/VirtualPathCore/cad-cache</c> on Windows).</summary>
    public static string GetDefaultCacheDirectory()
    {
        string baseDir = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(baseDir))
            baseDir = Path.Combine(Path.GetTempPath(), "VirtualPathCore");
        return Path.Combine(baseDir, "VirtualPathCore", "cad-cache");
    }

    /// <summary>Resolve the effective cache directory from this instance, the environment or the default.</summary>
    public string ResolveCacheDirectory()
    {
        if (!string.IsNullOrWhiteSpace(CacheDirectory))
            return Path.GetFullPath(CacheDirectory);
        string? env = Environment.GetEnvironmentVariable(EnvCacheDirectory);
        if (!string.IsNullOrWhiteSpace(env))
            return Path.GetFullPath(env);
        return GetDefaultCacheDirectory();
    }
}
