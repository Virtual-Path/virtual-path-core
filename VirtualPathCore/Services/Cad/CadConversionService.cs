using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// Entry point for CAD import: converts a DXF / STEP / IFC file into <c>model.glb</c> +
/// <c>metadata.json</c> through the Python sidecar (<c>tools/cad-convert</c>), with an on-disk
/// result cache keyed by the input SHA-256, format and deflection.
/// <para>
/// The cache entry layout is <c>&lt;cache&gt;/&lt;sha256&gt;/&lt;format&gt;-d&lt;deflection&gt;/</c>
/// containing <c>model.glb</c> and <c>metadata.json</c>. The sidecar writes into a staging
/// directory that is renamed into place only after the GLB and metadata validated, so a cache
/// entry is either complete or absent.
/// </para>
/// </summary>
public sealed class CadConversionService
{
    private readonly CadSidecarOptions _options;
    private readonly CadSidecarRunner _runner;
    private readonly Func<string, string?> _getEnvironmentVariable;

    /// <param name="options">Service and sidecar configuration.</param>
    /// <param name="processFactory">Process launcher (defaults to real child processes).</param>
    /// <param name="executableLocator">Executable lookup (defaults to PATH / file probing).</param>
    /// <param name="environmentReader">Environment lookup for the <c>VP_CAD_*</c> variables (defaults to the process environment).</param>
    public CadConversionService(
        CadSidecarOptions? options = null,
        ICadSidecarProcessFactory? processFactory = null,
        Func<string, string?>? executableLocator = null,
        Func<string, string?>? environmentReader = null)
    {
        _options = options ?? new CadSidecarOptions();
        _getEnvironmentVariable = environmentReader ?? Environment.GetEnvironmentVariable;
        _runner = new CadSidecarRunner(_options, processFactory, executableLocator, _getEnvironmentVariable);
    }

    public CadSidecarOptions Options => _options;

    public CadSidecarRunner Runner => _runner;

    /// <summary>Effective cache root directory (options → <c>VP_CAD_CACHE_DIR</c> → LocalAppData).</summary>
    public string CacheDirectory
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(_options.CacheDirectory))
                return Path.GetFullPath(_options.CacheDirectory!);
            string? env = _getEnvironmentVariable(CadSidecarOptions.EnvCacheDirectory);
            if (!string.IsNullOrWhiteSpace(env))
                return Path.GetFullPath(env!);
            return CadSidecarOptions.GetDefaultCacheDirectory();
        }
    }

    /// <summary>Resolve whether the sidecar can be launched (never throws).</summary>
    public CadSidecarAvailability CheckSidecar() => _runner.Resolve();

    /// <summary>Lowercase SHA-256 hex of a file, streamed in 64 KiB chunks.</summary>
    public static string ComputeFileSha256(string path, CancellationToken cancellationToken = default)
    {
        using var sha = SHA256.Create();
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        byte[] buffer = new byte[1 << 16];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sha.TransformBlock(buffer, 0, read, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!).ToLowerInvariant();
    }

    /// <summary>Cache directory that would hold the conversion of <paramref name="inputPath"/>.</summary>
    public string GetCacheEntryDirectory(string inputPath, string format = "auto", double? deflection = null)
    {
        string inputFull = ValidateInputPath(inputPath);
        string normalizedFormat = CadSidecarRunner.NormalizeFormat(format);
        double effectiveDeflection = ResolveDeflection(deflection);
        string sha = ComputeFileSha256(inputFull);
        return BuildCacheEntryDirectory(CacheDirectory, sha, normalizedFormat, effectiveDeflection);
    }

    /// <summary>
    /// Return the cached conversion for <paramref name="inputPath"/> when a complete, valid cache
    /// entry exists; otherwise null. Never invokes the sidecar.
    /// </summary>
    public async Task<CadImportResult?> TryGetCachedAsync(
        string inputPath,
        string format = "auto",
        double? deflection = null,
        CancellationToken cancellationToken = default)
    {
        string inputFull = ValidateInputPath(inputPath);
        string normalizedFormat = CadSidecarRunner.NormalizeFormat(format);
        double effectiveDeflection = ResolveDeflection(deflection);
        string cacheRoot = CacheDirectory;
        string sha = await Task.Run(() => ComputeFileSha256(inputFull, cancellationToken), cancellationToken).ConfigureAwait(false);
        string entryDir = BuildCacheEntryDirectory(cacheRoot, sha, normalizedFormat, effectiveDeflection);
        return await Task.Run(() => TryLoadCachedEntry(entryDir, inputFull, sha), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Convert <paramref name="inputPath"/> into GLB + metadata, or return the cached result when
    /// available. Progress is reported through <paramref name="progress"/> (Core stages
    /// <c>start</c> / <c>cache</c> plus the sidecar's NDJSON stages).
    /// </summary>
    /// <exception cref="FileNotFoundException">The input file does not exist.</exception>
    /// <exception cref="ArgumentException">Format or deflection is invalid.</exception>
    /// <exception cref="CadSidecarNotFoundException">The sidecar or its Python interpreter is missing.</exception>
    /// <exception cref="CadSidecarFailedException">The sidecar exited non-zero or reported an error event.</exception>
    /// <exception cref="CadSidecarTimeoutException">The sidecar exceeded <see cref="CadSidecarOptions.Timeout"/>.</exception>
    /// <exception cref="CadOutputInvalidException">Outputs are missing or metadata is invalid.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the conversion.</exception>
    public async Task<CadImportResult> ConvertAsync(
        string inputPath,
        string format = "auto",
        double? deflection = null,
        IProgress<CadConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string inputFull = ValidateInputPath(inputPath);
        string normalizedFormat = CadSidecarRunner.NormalizeFormat(format);
        double effectiveDeflection = ResolveDeflection(deflection);
        string cacheRoot = CacheDirectory;
        string sha = await Task.Run(() => ComputeFileSha256(inputFull, cancellationToken), cancellationToken).ConfigureAwait(false);

        if (_options.EnableCache)
        {
            string entryDir = BuildCacheEntryDirectory(cacheRoot, sha, normalizedFormat, effectiveDeflection);
            CadImportResult? cached = await Task.Run(() => TryLoadCachedEntry(entryDir, inputFull, sha), cancellationToken).ConfigureAwait(false);
            if (cached != null)
            {
                progress?.Report(new CadConversionProgress
                {
                    Stage = CadProgressStages.Cache,
                    Progress = 1.0,
                    Message = "Using cached CAD conversion"
                });
                return cached;
            }
        }

        // Fail fast with an actionable message before creating any directories or spawning anything.
        _runner.EnsureAvailable();

        string stagingParent = _options.EnableCache
            ? Path.Combine(cacheRoot, sha)
            : Path.Combine(Path.GetTempPath(), "VirtualPathCore", "cad");
        string variant = normalizedFormat + "-d" + FormatDeflection(effectiveDeflection);
        string staging = Path.Combine(stagingParent, (_options.EnableCache ? variant : "run") + ".tmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stagingParent);

        progress?.Report(new CadConversionProgress
        {
            Stage = CadProgressStages.Start,
            Progress = 0.0,
            Message = $"Converting {Path.GetFileName(inputFull)} ({normalizedFormat})"
        });

        try
        {
            CadSidecarRunResult run = await _runner
                .RunAsync(inputFull, staging, normalizedFormat, effectiveDeflection, progress, cancellationToken)
                .ConfigureAwait(false);

            CadMetadata metadata = LoadStagedMetadata(staging, inputFull, sha);
            var issues = CadMetadataJson.Validate(metadata);
            if (issues.Count > 0)
                throw new CadOutputInvalidException("CAD metadata failed validation: " + string.Join("; ", issues));
            if (!TryResolveGlbPath(staging, metadata, out string stagedGlb) || !File.Exists(stagedGlb))
            {
                throw new CadOutputInvalidException(
                    $"CAD sidecar did not produce the expected GLB file (glb.path = '{metadata.Glb.Path}') in '{staging}'.");
            }

            string finalDir = staging;
            if (_options.EnableCache)
            {
                string entryDir = BuildCacheEntryDirectory(cacheRoot, sha, normalizedFormat, effectiveDeflection);
                Directory.CreateDirectory(Path.GetDirectoryName(entryDir)!);
                finalDir = PromoteStagingDirectory(staging, entryDir, inputFull, sha);
            }

            if (!TryResolveGlbPath(finalDir, metadata, out string finalGlb) || !File.Exists(finalGlb))
                throw new CadOutputInvalidException($"The converted GLB is missing after finalizing '{finalDir}'.");

            return new CadImportResult
            {
                InputPath = inputFull,
                OutputDirectory = finalDir,
                GlbPath = finalGlb,
                MetadataPath = Path.Combine(finalDir, CadSidecarRunner.MetadataFileName),
                Metadata = metadata,
                FromCache = false,
                ConversionTime = run.Elapsed
            };
        }
        catch
        {
            TryDeleteDirectory(staging);
            throw;
        }
    }

    private static string PromoteStagingDirectory(string staging, string entryDir, string inputFull, string sha256)
    {
        if (Directory.Exists(entryDir))
        {
            // Another conversion finished first: keep the existing entry only when it is complete.
            if (TryLoadCachedEntry(entryDir, inputFull, sha256) != null)
            {
                TryDeleteDirectory(staging);
                return entryDir;
            }
            // The existing entry is damaged/partial (e.g. a deleted GLB): replace it with the fresh output.
            TryDeleteDirectory(entryDir);
        }
        try
        {
            Directory.Move(staging, entryDir);
            return entryDir;
        }
        catch (IOException ex)
        {
            if (TryLoadCachedEntry(entryDir, inputFull, sha256) != null)
            {
                TryDeleteDirectory(staging);
                return entryDir;
            }
            throw new CadConversionException("cache_error", $"Could not finalize the CAD cache entry '{entryDir}': {ex.Message}", ex);
        }
    }

    private static CadMetadata LoadStagedMetadata(string staging, string inputFull, string sha256)
    {
        string metadataPath = Path.Combine(staging, CadSidecarRunner.MetadataFileName);
        if (!File.Exists(metadataPath))
            throw new CadOutputInvalidException($"CAD sidecar did not write metadata.json to '{staging}'.");
        CadMetadata metadata;
        try
        {
            metadata = CadMetadataJson.Load(metadataPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new CadOutputInvalidException($"CAD metadata could not be read from '{metadataPath}': {ex.Message}", ex);
        }
        if (string.IsNullOrWhiteSpace(metadata.Source.Sha256))
            metadata.Source.Sha256 = sha256;
        if (string.IsNullOrWhiteSpace(metadata.Source.Path))
            metadata.Source.Path = inputFull;
        if (string.IsNullOrWhiteSpace(metadata.Source.FileName))
            metadata.Source.FileName = Path.GetFileName(inputFull);
        return metadata;
    }

    private static CadImportResult? TryLoadCachedEntry(string entryDir, string inputFull, string expectedSha256)
    {
        try
        {
            string metadataPath = Path.Combine(entryDir, CadSidecarRunner.MetadataFileName);
            if (!File.Exists(metadataPath))
                return null;
            CadMetadata metadata = CadMetadataJson.Load(metadataPath);
            if (!string.Equals(metadata.Source.Sha256, expectedSha256, StringComparison.OrdinalIgnoreCase))
                return null;
            if (CadMetadataJson.Validate(metadata).Count > 0)
                return null;
            if (!TryResolveGlbPath(entryDir, metadata, out string glbPath) || !File.Exists(glbPath))
                return null;
            return new CadImportResult
            {
                InputPath = inputFull,
                OutputDirectory = entryDir,
                GlbPath = glbPath,
                MetadataPath = metadataPath,
                Metadata = metadata,
                FromCache = true
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or CadConversionException)
        {
            // A damaged or partial cache entry is treated as a miss; the next conversion overwrites it.
            return null;
        }
    }

    private static bool TryResolveGlbPath(string directory, CadMetadata metadata, out string glbPath)
    {
        glbPath = "";
        string relative = string.IsNullOrWhiteSpace(metadata.Glb?.Path) ? CadSidecarRunner.GlbFileName : metadata.Glb!.Path;
        if (!CadMetadataJson.IsSafeRelativePath(relative))
            return false;
        try
        {
            string rootFull = Path.GetFullPath(directory);
            string candidate = Path.GetFullPath(Path.Combine(rootFull, relative.Replace('/', Path.DirectorySeparatorChar)));
            string prefix = rootFull.EndsWith(Path.DirectorySeparatorChar) ? rootFull : rootFull + Path.DirectorySeparatorChar;
            StringComparison comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!candidate.StartsWith(prefix, comparison))
                return false;
            glbPath = candidate;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    private static string BuildCacheEntryDirectory(string cacheRoot, string sha256, string format, double deflection)
        => Path.Combine(cacheRoot, sha256, format + "-d" + FormatDeflection(deflection));

    private static string FormatDeflection(double deflection)
        => deflection.ToString("0.######", CultureInfo.InvariantCulture);

    private double ResolveDeflection(double? deflection)
    {
        double value = deflection ?? _options.Deflection ?? 1.0;
        CadSidecarRunner.ValidateDeflection(value);
        return value;
    }

    private static string ValidateInputPath(string inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
            throw new ArgumentException("Input path is required.", nameof(inputPath));
        string full = Path.GetFullPath(inputPath);
        if (!File.Exists(full))
            throw new FileNotFoundException($"CAD input file not found: {full}", full);
        return full;
    }

    private static void TryDeleteDirectory(string directory)
    {
        try
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of a staging directory.
        }
    }
}
