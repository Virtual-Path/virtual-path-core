using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Cad;

/// <summary>
/// One progress event of a CAD conversion. Stages emitted by the Core service are
/// <see cref="CadProgressStages.Start"/> and <see cref="CadProgressStages.Cache"/>; stages forwarded
/// from the Python sidecar are <c>detect</c>, <c>parse</c>, <c>convert</c>, <c>export</c>,
/// <c>done</c> and <c>error</c>.
/// </summary>
public sealed record CadConversionProgress
{
    /// <summary>Machine-readable stage name (lower case, e.g. <c>parse</c>).</summary>
    [JsonPropertyName("stage")]
    public string Stage { get; init; } = "";

    /// <summary>Normalized progress in <c>[0, 1]</c>.</summary>
    [JsonPropertyName("progress")]
    public double Progress { get; init; }

    /// <summary>Optional human-readable description.</summary>
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    /// <summary>Error text for <c>stage == "error"</c> events.</summary>
    [JsonPropertyName("error")]
    public string? Error { get; init; }

    /// <summary>Stable error code for error events (e.g. <c>dependency_missing</c>).</summary>
    [JsonPropertyName("code")]
    public string? Code { get; init; }

    /// <summary>Remediation hint for error events.</summary>
    [JsonPropertyName("hint")]
    public string? Hint { get; init; }

    /// <summary>Elapsed milliseconds reported by the sidecar, when available.</summary>
    [JsonPropertyName("elapsedMs")]
    public long? ElapsedMs { get; init; }

    /// <summary>Progress as a percentage in <c>[0, 100]</c>.</summary>
    [JsonIgnore]
    public double Percent => Progress * 100.0;

    public override string ToString()
        => $"{Stage} {Percent:0}%" + (string.IsNullOrEmpty(Message) ? "" : $" - {Message}");
}

/// <summary>Stage names used by <see cref="CadConversionProgress"/>.</summary>
public static class CadProgressStages
{
    public const string Start = "start";
    public const string Cache = "cache";
    public const string Detect = "detect";
    public const string Parse = "parse";
    public const string Convert = "convert";
    public const string Export = "export";
    public const string Done = "done";
    public const string Error = "error";
}
