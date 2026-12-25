using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace VirtualPathCore.Services.Cad;

/// <summary>Everything needed to launch one sidecar process.</summary>
public sealed class CadSidecarInvocation
{
    public string Executable { get; init; } = "";
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();
    public string WorkingDirectory { get; init; } = "";
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>();

    /// <summary>Requested format flag forwarded to the sidecar (<c>auto</c>, <c>dxf</c>, <c>step</c>, <c>ifc</c>).</summary>
    public string Format { get; init; } = "auto";

    public string InputPath { get; init; } = "";
    public string OutputDirectory { get; init; } = "";

    /// <summary>All arguments except the executable, in order.</summary>
    public IReadOnlyList<string> AllArguments => Arguments;

    public string ArgumentLine => string.Join(" ", Arguments.Select(Quote));

    public override string ToString() => Quote(Executable) + " " + ArgumentLine;

    internal static string Quote(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "\"\"";
        return value.Any(char.IsWhiteSpace) || value.Contains('"') ? "\"" + value.Replace("\"", "\\\"") + "\"" : value;
    }
}

/// <summary>
/// Abstraction over the child process so tests can drive <see cref="CadSidecarRunner"/> without
/// spawning Python. The real implementation wraps <see cref="Process"/>.
/// </summary>
public interface ICadSidecarProcess : IAsyncDisposable
{
    /// <summary>Start the process. Throws when the executable cannot be launched.</summary>
    void Start();

    bool HasExited { get; }

    /// <summary>Valid after the process exited.</summary>
    int ExitCode { get; }

    /// <summary>Reads the next stdout line, or null at end of stream.</summary>
    Task<string?> ReadStandardOutputLineAsync(CancellationToken cancellationToken);

    /// <summary>Reads the next stderr line, or null at end of stream.</summary>
    Task<string?> ReadStandardErrorLineAsync(CancellationToken cancellationToken);

    Task WaitForExitAsync(CancellationToken cancellationToken);

    /// <summary>Terminates the process (including children); safe to call more than once.</summary>
    void Kill();
}

/// <summary>Creates processes for sidecar invocations (replaceable in tests).</summary>
public interface ICadSidecarProcessFactory
{
    ICadSidecarProcess Create(CadSidecarInvocation invocation);
}

/// <summary>Starts the sidecar as a real child process with redirected stdio and no console window.</summary>
public sealed class SystemCadSidecarProcessFactory : ICadSidecarProcessFactory
{
    public static SystemCadSidecarProcessFactory Instance { get; } = new();

    public ICadSidecarProcess Create(CadSidecarInvocation invocation) => new SystemCadSidecarProcess(invocation);
}

internal sealed class SystemCadSidecarProcess : ICadSidecarProcess
{
    private readonly Process _process;

    public SystemCadSidecarProcess(CadSidecarInvocation invocation)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = invocation.Executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
            WorkingDirectory = string.IsNullOrWhiteSpace(invocation.WorkingDirectory)
                ? Environment.CurrentDirectory
                : invocation.WorkingDirectory
        };
        foreach (string argument in invocation.Arguments)
            startInfo.ArgumentList.Add(argument);
        foreach (KeyValuePair<string, string> pair in invocation.Environment)
            startInfo.Environment[pair.Key] = pair.Value;
        _process = new Process { StartInfo = startInfo, EnableRaisingEvents = true };
    }

    public void Start()
    {
        if (!_process.Start())
            throw new InvalidOperationException("The CAD sidecar process could not be started.");
        try
        {
            // Close stdin immediately so the child can never block waiting for input.
            _process.StandardInput.Close();
        }
        catch (Exception)
        {
            // Best effort only.
        }
    }

    public bool HasExited
    {
        get
        {
            try { return _process.HasExited; }
            catch (InvalidOperationException) { return true; }
        }
    }

    public int ExitCode => _process.ExitCode;

    public Task<string?> ReadStandardOutputLineAsync(CancellationToken cancellationToken)
        => _process.StandardOutput.ReadLineAsync(cancellationToken).AsTask();

    public Task<string?> ReadStandardErrorLineAsync(CancellationToken cancellationToken)
        => _process.StandardError.ReadLineAsync(cancellationToken).AsTask();

    public Task WaitForExitAsync(CancellationToken cancellationToken)
        => _process.WaitForExitAsync(cancellationToken);

    public void Kill()
    {
        try
        {
            if (!_process.HasExited)
                _process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // The process may have exited between the check and the kill.
        }
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            _process.Dispose();
        }
        catch (Exception)
        {
            // Ignore disposal races.
        }
        return ValueTask.CompletedTask;
    }
}
