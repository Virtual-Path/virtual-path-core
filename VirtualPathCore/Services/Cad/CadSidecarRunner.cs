using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Cad;

namespace VirtualPathCore.Services.Cad;

/// <summary>Outcome of one sidecar run (exit code 0 and both output files present).</summary>
public sealed class CadSidecarRunResult
{
    public int ExitCode { get; init; }
    public TimeSpan Elapsed { get; init; }
    public IReadOnlyList<string> StdoutLines { get; init; } = Array.Empty<string>();
    public string Stdout { get; init; } = "";
    public string Stderr { get; init; } = "";
    public string GlbPath { get; init; } = "";
    public string MetadataPath { get; init; } = "";
    public CadSidecarInvocation Invocation { get; init; } = new();
}

/// <summary>
/// Runs the Python CAD sidecar (<c>python -m cad_convert --input ... --output ... --format ...
/// --deflection ... --json-progress</c>) as a child process, streams its NDJSON progress events,
/// enforces a timeout and kills the process tree on timeout or cancellation.
/// </summary>
public sealed class CadSidecarRunner
{
    public const string GlbFileName = "model.glb";
    public const string MetadataFileName = "metadata.json";

    private static readonly string[] SupportedFormats = { "auto", "dxf", "step", "ifc" };

    private readonly CadSidecarOptions _options;
    private readonly ICadSidecarProcessFactory _processFactory;
    private readonly Func<string, string?> _executableLocator;
    private readonly Func<string, string?> _getEnvironmentVariable;

    /// <param name="options">Sidecar configuration.</param>
    /// <param name="processFactory">Process launcher (defaults to real child processes).</param>
    /// <param name="executableLocator">Executable lookup (defaults to PATH / file probing).</param>
    /// <param name="environmentReader">Environment lookup for the <c>VP_CAD_*</c> variables (defaults to the process environment).</param>
    public CadSidecarRunner(
        CadSidecarOptions? options = null,
        ICadSidecarProcessFactory? processFactory = null,
        Func<string, string?>? executableLocator = null,
        Func<string, string?>? environmentReader = null)
    {
        _options = options ?? new CadSidecarOptions();
        _processFactory = processFactory ?? SystemCadSidecarProcessFactory.Instance;
        _executableLocator = executableLocator ?? CadExecutableResolver.Resolve;
        _getEnvironmentVariable = environmentReader ?? Environment.GetEnvironmentVariable;
    }

    public CadSidecarOptions Options => _options;

    /// <summary>
    /// Resolve how the sidecar would be started without launching anything. Never throws; inspect
    /// <see cref="CadSidecarAvailability.Available"/>, <see cref="CadSidecarAvailability.Problem"/>
    /// and <see cref="CadSidecarAvailability.Hint"/>.
    /// </summary>
    public CadSidecarAvailability Resolve()
    {
        string? commandOverride = FirstNonEmpty(
            _options.SidecarCommand,
            _getEnvironmentVariable(CadSidecarOptions.EnvSidecarCommand));
        string? sidecarDirectory = CadSidecarLocator.ResolveSidecarDirectory(
            _options.SidecarDirectory,
            searchRoots: null,
            environmentReader: _getEnvironmentVariable);
        string? pythonOverride = FirstNonEmpty(
            _options.PythonExecutable,
            _getEnvironmentVariable(CadSidecarOptions.EnvPython));

        if (commandOverride != null)
        {
            IReadOnlyList<string> tokens = CadCommandLine.Split(commandOverride);
            if (tokens.Count == 0)
                return Unavailable("The configured CAD sidecar command is empty.", CadSidecarLocator.InstallHint);
            string? resolved = _executableLocator(tokens[0]);
            if (resolved == null)
            {
                return Unavailable(
                    $"CAD sidecar command executable '{tokens[0]}' (from {CadSidecarOptions.EnvSidecarCommand} / SidecarCommand) was not found.",
                    CadSidecarLocator.InstallHint);
            }
            return new CadSidecarAvailability
            {
                Available = true,
                Executable = resolved,
                Arguments = tokens.Skip(1).ToArray(),
                SidecarDirectory = sidecarDirectory,
                WorkingDirectory = sidecarDirectory ?? Environment.CurrentDirectory,
                FromCommandOverride = true
            };
        }

        if (sidecarDirectory == null)
        {
            return Unavailable(
                $"CAD sidecar not found: could not locate tools/cad-convert/{CadSidecarLocator.PackageDirectoryName}/{CadSidecarLocator.PackageEntryFileName} " +
                $"from the application directory ('{AppContext.BaseDirectory}') or the current directory ('{Environment.CurrentDirectory}'), " +
                $"and {CadSidecarOptions.EnvSidecarDirectory} is not set.",
                CadSidecarLocator.InstallHint);
        }

        var prefix = new List<string>();
        bool usesVenv = false;
        if (pythonOverride != null)
        {
            IReadOnlyList<string> tokens = CadCommandLine.Split(pythonOverride);
            if (tokens.Count == 0)
                return Unavailable($"The configured Python executable ({CadSidecarOptions.EnvPython} / PythonExecutable) is empty.", CadSidecarLocator.InstallHint);
            string? resolved = _executableLocator(tokens[0]);
            if (resolved == null)
            {
                return Unavailable(
                    $"Python executable '{tokens[0]}' (from {CadSidecarOptions.EnvPython} / PythonExecutable) was not found.",
                    CadSidecarLocator.InstallHint);
            }
            prefix.Add(resolved);
            prefix.AddRange(tokens.Skip(1));
        }
        else
        {
            string? venvPython = CadSidecarLocator.FindVenvPython(sidecarDirectory);
            if (venvPython != null)
            {
                prefix.Add(venvPython);
                usesVenv = true;
            }
            else
            {
                bool windows = OperatingSystem.IsWindows();
                string[] candidates = windows ? new[] { "py", "python", "python3" } : new[] { "python3", "python" };
                string? found = null;
                string? foundName = null;
                foreach (string candidate in candidates)
                {
                    found = _executableLocator(candidate);
                    if (found != null)
                    {
                        foundName = candidate;
                        break;
                    }
                }
                if (found == null)
                {
                    return Unavailable(
                        $"Python 3 interpreter not found (tried {string.Join(", ", candidates)}) and '{sidecarDirectory}' has no .venv.",
                        CadSidecarLocator.InstallHint);
                }
                prefix.Add(found);
                if (string.Equals(foundName, "py", StringComparison.OrdinalIgnoreCase))
                    prefix.Add("-3");
            }
        }

        var arguments = new List<string>(prefix.Skip(1)) { "-m", "cad_convert" };
        return new CadSidecarAvailability
        {
            Available = true,
            Executable = prefix[0],
            Arguments = arguments,
            SidecarDirectory = sidecarDirectory,
            WorkingDirectory = sidecarDirectory,
            UsesVenv = usesVenv
        };
    }

    /// <summary>Checks availability and throws an actionable <see cref="CadSidecarNotFoundException"/> when missing.</summary>
    public CadSidecarAvailability EnsureAvailable()
    {
        CadSidecarAvailability availability = Resolve();
        if (!availability.Available)
        {
            throw new CadSidecarNotFoundException(
                availability.Problem ?? "The CAD sidecar is not available.",
                availability.Hint ?? CadSidecarLocator.InstallHint);
        }
        return availability;
    }

    /// <summary>Build the full invocation (command, converter arguments and environment) for one conversion.</summary>
    public CadSidecarInvocation BuildInvocation(string inputPath, string outputDirectory, string format = "auto", double? deflection = null)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
            throw new ArgumentException("Input path is required.", nameof(inputPath));
        if (string.IsNullOrWhiteSpace(outputDirectory))
            throw new ArgumentException("Output directory is required.", nameof(outputDirectory));

        string normalizedFormat = NormalizeFormat(format);
        double effectiveDeflection = deflection ?? _options.Deflection ?? 1.0;
        ValidateDeflection(effectiveDeflection);

        CadSidecarAvailability availability = EnsureAvailable();
        string inputFull = Path.GetFullPath(inputPath);
        string outputFull = Path.GetFullPath(outputDirectory);

        var arguments = new List<string>(availability.Arguments)
        {
            "--input", inputFull,
            "--output", outputFull,
            "--format", normalizedFormat,
            "--deflection", effectiveDeflection.ToString("0.######", CultureInfo.InvariantCulture),
            "--json-progress"
        };

        var environment = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["PYTHONIOENCODING"] = "utf-8",
            ["PYTHONUNBUFFERED"] = "1",
            ["PYTHONDONTWRITEBYTECODE"] = "1"
        };
        if (!string.IsNullOrEmpty(availability.SidecarDirectory))
        {
            string existing = _getEnvironmentVariable("PYTHONPATH") ?? "";
            environment["PYTHONPATH"] = existing.Length == 0
                ? availability.SidecarDirectory!
                : availability.SidecarDirectory! + Path.PathSeparator + existing;
        }

        return new CadSidecarInvocation
        {
            Executable = availability.Executable!,
            Arguments = arguments,
            WorkingDirectory = availability.WorkingDirectory ?? Environment.CurrentDirectory,
            Environment = environment,
            Format = normalizedFormat,
            InputPath = inputFull,
            OutputDirectory = outputFull
        };
    }

    /// <summary>
    /// Run the sidecar to completion. Progress events are reported as they arrive. Throws
    /// <see cref="CadSidecarNotFoundException"/>, <see cref="CadSidecarFailedException"/>,
    /// <see cref="CadSidecarTimeoutException"/> or <see cref="OperationCanceledException"/>.
    /// </summary>
    public async Task<CadSidecarRunResult> RunAsync(
        string inputPath,
        string outputDirectory,
        string format = "auto",
        double? deflection = null,
        IProgress<CadConversionProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        CadSidecarInvocation invocation = BuildInvocation(inputPath, outputDirectory, format, deflection);
        Directory.CreateDirectory(invocation.OutputDirectory);

        var stdoutLines = new List<string>();
        var stderrLines = new List<string>();
        string? errorMessage = null;
        string? errorCode = null;
        string? errorHint = null;
        var gate = new object();
        var stopwatch = Stopwatch.StartNew();

        await using ICadSidecarProcess process = _processFactory.Create(invocation);
        try
        {
            process.Start();
        }
        catch (Exception ex) when (ex is not CadConversionException and not OperationCanceledException)
        {
            throw new CadSidecarNotFoundException(
                $"Failed to start CAD sidecar '{invocation.Executable}': {ex.Message}",
                CadSidecarLocator.InstallHint,
                ex);
        }

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_options.Timeout > TimeSpan.Zero)
            timeoutCts.CancelAfter(_options.Timeout);
        CancellationToken token = timeoutCts.Token;

        async Task ReadStdoutAsync()
        {
            while (true)
            {
                string? line = await process.ReadStandardOutputLineAsync(token).ConfigureAwait(false);
                if (line == null)
                    break;
                line = line.Trim();
                if (line.Length == 0)
                    continue;
                lock (gate)
                    stdoutLines.Add(line);
                if (TryParseEvent(line, out CadConversionProgress? evt) && evt != null)
                {
                    if (string.Equals(evt.Stage, CadProgressStages.Error, StringComparison.OrdinalIgnoreCase))
                    {
                        lock (gate)
                        {
                            errorMessage ??= evt.Error ?? evt.Message ?? line;
                            errorCode ??= evt.Code;
                            errorHint ??= evt.Hint;
                        }
                    }
                    try
                    {
                        progress?.Report(evt);
                    }
                    catch (Exception)
                    {
                        // A faulty progress handler must never break the conversion.
                    }
                }
            }
        }

        async Task ReadStderrAsync()
        {
            while (true)
            {
                string? line = await process.ReadStandardErrorLineAsync(token).ConfigureAwait(false);
                if (line == null)
                    break;
                lock (gate)
                    stderrLines.Add(line);
            }
        }

        Task stdoutTask = ReadStdoutAsync();
        Task stderrTask = ReadStderrAsync();
        Task exitTask = process.WaitForExitAsync(CancellationToken.None);

        try
        {
            await exitTask.WaitAsync(token).ConfigureAwait(false);
            // The process exited; drain remaining output (still bounded by timeout / cancellation).
            await Task.WhenAll(stdoutTask, stderrTask).WaitAsync(token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            process.Kill();
            await DrainAsync(exitTask, stdoutTask, stderrTask).ConfigureAwait(false);
            throw;
        }
        catch (OperationCanceledException) when (timeoutCts.IsCancellationRequested)
        {
            process.Kill();
            await DrainAsync(exitTask, stdoutTask, stderrTask).ConfigureAwait(false);
            string stderrSnapshot = string.Join("\n", Snapshot(stderrLines, gate));
            throw new CadSidecarTimeoutException(
                $"CAD sidecar timed out after {_options.Timeout.TotalSeconds:0.#} s while converting '{Path.GetFileName(invocation.InputPath)}'. " +
                "The process was terminated; increase CadSidecarOptions.Timeout or reduce model complexity.",
                _options.Timeout,
                stderrSnapshot);
        }

        stopwatch.Stop();
        int exitCode = process.ExitCode;
        string stdoutText = string.Join("\n", Snapshot(stdoutLines, gate));
        string stderrText = string.Join("\n", Snapshot(stderrLines, gate));
        string glbPath = Path.Combine(invocation.OutputDirectory, GlbFileName);
        string metadataPath = Path.Combine(invocation.OutputDirectory, MetadataFileName);

        if (exitCode != 0)
        {
            string detail = !string.IsNullOrWhiteSpace(errorMessage)
                ? errorMessage!
                : ExtractStderrSummary(stderrText) ?? "the sidecar exited without an error message";
            string hintSuffix = string.IsNullOrWhiteSpace(errorHint) ? "" : " Hint: " + errorHint;
            throw new CadSidecarFailedException(
                $"CAD sidecar failed (exit code {exitCode}, format '{invocation.Format}', input '{Path.GetFileName(invocation.InputPath)}'): {detail}{hintSuffix}",
                exitCode,
                stderrText,
                errorMessage,
                errorCode,
                errorHint);
        }

        if (!string.IsNullOrWhiteSpace(errorMessage))
        {
            throw new CadSidecarFailedException(
                $"CAD sidecar reported an error although it exited with code 0: {errorMessage}",
                exitCode,
                stderrText,
                errorMessage,
                errorCode,
                errorHint);
        }

        return new CadSidecarRunResult
        {
            ExitCode = exitCode,
            Elapsed = stopwatch.Elapsed,
            StdoutLines = Snapshot(stdoutLines, gate),
            Stdout = stdoutText,
            Stderr = stderrText,
            GlbPath = glbPath,
            MetadataPath = metadataPath,
            Invocation = invocation
        };
    }

    /// <summary>Validate / normalize a format argument (<c>auto</c>, <c>dxf</c>, <c>step</c>, <c>ifc</c>).</summary>
    public static string NormalizeFormat(string? format)
    {
        string normalized = (format ?? "auto").Trim().ToLowerInvariant();
        if (normalized.Length == 0)
            normalized = "auto";
        if (!SupportedFormats.Contains(normalized, StringComparer.Ordinal))
            throw new ArgumentException($"Unsupported CAD format '{format}'. Supported values: {string.Join(", ", SupportedFormats)}.", nameof(format));
        return normalized;
    }

    public static void ValidateDeflection(double deflection)
    {
        if (!double.IsFinite(deflection) || deflection <= 0 || deflection > 1000)
            throw new ArgumentOutOfRangeException(nameof(deflection), deflection, "Deflection must be a finite number in (0, 1000] millimetres.");
    }

    private static async Task DrainAsync(params Task[] tasks)
    {
        // Observe faults on the reader / exit tasks: killing the sidecar closes its pipes, so an in-flight
        // ReadLineAsync can throw after the runner has already returned. Reading Exception marks those tasks
        // observed instead of leaving unobserved task exceptions behind; waiting is still bounded to 2 s.
        Task[] observed = tasks
            .Select(t => t.ContinueWith(static completed => _ = completed.Exception, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default))
            .ToArray();
        await Task.WhenAny(Task.WhenAll(observed), Task.Delay(TimeSpan.FromSeconds(2))).ConfigureAwait(false);
    }

    private static List<string> Snapshot(List<string> lines, object gate)
    {
        lock (gate)
            return new List<string>(lines);
    }

    private static string? ExtractStderrSummary(string stderr)
    {
        if (string.IsNullOrWhiteSpace(stderr))
            return null;
        string[] lines = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            if (!string.IsNullOrWhiteSpace(lines[i]))
                return lines[i];
        }
        return null;
    }

    private static string? FirstNonEmpty(string? first, string? second)
        => !string.IsNullOrWhiteSpace(first) ? first!.Trim() : !string.IsNullOrWhiteSpace(second) ? second!.Trim() : null;

    private static CadSidecarAvailability Unavailable(string problem, string hint) => new()
    {
        Available = false,
        Problem = problem,
        Hint = hint
    };

    /// <summary>Parse one NDJSON progress line; returns false for non-JSON log lines.</summary>
    public static bool TryParseEvent(string line, out CadConversionProgress? progress)
    {
        progress = null;
        if (string.IsNullOrWhiteSpace(line))
            return false;
        string trimmed = line.Trim();
        if (trimmed[0] != '{')
            return false;
        try
        {
            using JsonDocument document = JsonDocument.Parse(trimmed);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return false;
            if (!root.TryGetProperty("stage", out JsonElement stageElement) || stageElement.ValueKind != JsonValueKind.String)
                return false;
            string stage = stageElement.GetString() ?? "";
            if (stage.Length == 0)
                return false;

            double value = 0;
            if (root.TryGetProperty("progress", out JsonElement progressElement)
                && progressElement.ValueKind == JsonValueKind.Number
                && progressElement.TryGetDouble(out double parsed)
                && double.IsFinite(parsed))
            {
                value = Math.Clamp(parsed, 0.0, 1.0);
            }

            long? elapsedMs = null;
            if (root.TryGetProperty("elapsedMs", out JsonElement elapsedElement)
                && elapsedElement.ValueKind == JsonValueKind.Number
                && elapsedElement.TryGetInt64(out long parsedMs))
            {
                elapsedMs = parsedMs;
            }

            progress = new CadConversionProgress
            {
                Stage = stage,
                Progress = value,
                Message = GetString(root, "message"),
                Error = GetString(root, "error"),
                Code = GetString(root, "code"),
                Hint = GetString(root, "hint"),
                ElapsedMs = elapsedMs
            };
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? GetString(JsonElement root, string name)
        => root.TryGetProperty(name, out JsonElement element) && element.ValueKind == JsonValueKind.String
            ? element.GetString()
            : null;
}
