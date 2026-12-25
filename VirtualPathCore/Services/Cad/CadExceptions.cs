using System;

namespace VirtualPathCore.Services.Cad;

/// <summary>Base class for expected CAD import failures. <see cref="Code"/> is a stable machine-readable tag.</summary>
public class CadConversionException : Exception
{
    public CadConversionException(string code, string message, Exception? innerException = null)
        : base(message, innerException)
    {
        Code = code;
    }

    /// <summary>Stable error code: <c>sidecar_not_found</c>, <c>sidecar_failed</c>, <c>sidecar_timeout</c>, <c>invalid_output</c>, …</summary>
    public string Code { get; }
}

/// <summary>
/// The CAD sidecar (Python converter) or its Python interpreter could not be located. The message
/// always contains both the detected problem and the remediation hint.
/// </summary>
public sealed class CadSidecarNotFoundException : CadConversionException
{
    public CadSidecarNotFoundException(string message, string? hint = null, Exception? innerException = null)
        : base("sidecar_not_found", hint == null ? message : message + " " + hint, innerException)
    {
        Hint = hint;
    }

    public string? Hint { get; }
}

/// <summary>The sidecar ran but exited with a non-zero exit code or reported an error event.</summary>
public sealed class CadSidecarFailedException : CadConversionException
{
    public CadSidecarFailedException(
        string message,
        int exitCode,
        string stderr,
        string? errorLine = null,
        string? errorCode = null,
        string? hint = null,
        Exception? innerException = null)
        : base("sidecar_failed", message, innerException)
    {
        ExitCode = exitCode;
        Stderr = stderr ?? "";
        ErrorLine = errorLine;
        ErrorCode = errorCode;
        Hint = hint;
    }

    public int ExitCode { get; }

    /// <summary>Everything the sidecar wrote to stderr.</summary>
    public string Stderr { get; }

    /// <summary>The JSON error event message, when one was printed.</summary>
    public string? ErrorLine { get; }

    /// <summary>Error code reported by the sidecar error event (e.g. <c>dependency_missing</c>).</summary>
    public string? ErrorCode { get; }

    public string? Hint { get; }
}

/// <summary>The sidecar did not finish within <see cref="CadSidecarOptions.Timeout"/> and was killed.</summary>
public sealed class CadSidecarTimeoutException : CadConversionException
{
    public CadSidecarTimeoutException(string message, TimeSpan timeout, string stderr, Exception? innerException = null)
        : base("sidecar_timeout", message, innerException)
    {
        Timeout = timeout;
        Stderr = stderr ?? "";
    }

    public TimeSpan Timeout { get; }

    public string Stderr { get; }
}

/// <summary>The sidecar exited successfully but its outputs (GLB, metadata) are missing or invalid.</summary>
public sealed class CadOutputInvalidException : CadConversionException
{
    public CadOutputInvalidException(string message, Exception? innerException = null)
        : base("invalid_output", message, innerException)
    {
    }
}
