using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Models.Scenario;

namespace VirtualPathCore.Services;

/// <summary>Friendly error raised by <see cref="ISimRunClient"/> implementations (network, HTTP status, invalid payloads).</summary>
public sealed class SimRunClientException : Exception
{
    /// <summary>HTTP status code when the server answered with an error status; null for transport / payload errors.</summary>
    public int? StatusCode { get; }

    public SimRunClientException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}

/// <summary>Data source used by the playback panel to fetch run records, event logs and scenarios from <c>virtual-path-sim</c>.</summary>
public interface ISimRunClient
{
    /// <summary><c>GET {base}/api/v1/sim-runs/{runId}</c> → run record.</summary>
    Task<SimRunRecord> GetRunAsync(string baseUrl, string runId, CancellationToken cancellationToken = default);

    /// <summary><c>GET {base}/api/v1/sim-runs/{runId}/events?seed=N</c> → parsed NDJSON event log (seed omitted when null).</summary>
    Task<PlaybackEventLog> GetEventsAsync(string baseUrl, string runId, int? seed, double? horizon = null, IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary><c>GET {base}/api/v1/scenarios/{scenarioId}</c> → Scenario v1 document.</summary>
    Task<ScenarioV1> GetScenarioAsync(string baseUrl, string scenarioId, CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP client for the <c>virtual-path-sim</c> REST API (<c>/api/v1</c>): run records, NDJSON event logs and
/// scenarios. The base URL may be the service root (<c>http://localhost:8090</c>) or already include
/// <c>/api/v1</c>. Event logs are stream-parsed as they download, so large logs do not need to be buffered whole.
/// </summary>
public sealed class SimRunClient : ISimRunClient
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromMinutes(5) };

    private readonly HttpClient _http;

    public SimRunClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? SharedHttpClient;
    }

    /// <summary>
    /// Build an absolute endpoint URI from a user-entered base URL and a path relative to <c>/api/v1</c>
    /// (for example <c>sim-runs/run_abc/events?seed=1</c>). A trailing slash or <c>/api/v1</c> in the base URL is
    /// normalised away. Throws <see cref="SimRunClientException"/> for an empty or non-http(s) URL.
    /// </summary>
    public static Uri BuildEndpoint(string? baseUrl, string relativePath)
    {
        if (string.IsNullOrWhiteSpace(baseUrl))
            throw new SimRunClientException("Enter the simulation server URL (for example http://localhost:8090).");
        string trimmed = baseUrl!.Trim().TrimEnd('/');
        const string apiSuffix = "/api/v1";
        if (trimmed.EndsWith(apiSuffix, StringComparison.OrdinalIgnoreCase))
            trimmed = trimmed.Substring(0, trimmed.Length - apiSuffix.Length);
        string combined = trimmed + apiSuffix + "/" + (relativePath ?? "").TrimStart('/');
        if (!Uri.TryCreate(combined, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            throw new SimRunClientException($"'{baseUrl}' is not a valid http(s) simulation server URL.");
        return uri;
    }

    public async Task<SimRunRecord> GetRunAsync(string baseUrl, string runId, CancellationToken cancellationToken = default)
    {
        RequireId(runId, "run id");
        var uri = BuildEndpoint(baseUrl, "sim-runs/" + Uri.EscapeDataString(runId.Trim()));
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
            throw new SimRunClientException("The simulation server returned an empty run record.");
        try
        {
            return SimRunRecordJson.Parse(body);
        }
        catch (InvalidDataException ex)
        {
            throw new SimRunClientException("The simulation server returned an invalid run record: " + ex.Message, innerException: ex);
        }
    }

    public async Task<PlaybackEventLog> GetEventsAsync(string baseUrl, string runId, int? seed, double? horizon = null,
        IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        RequireId(runId, "run id");
        string path = "sim-runs/" + Uri.EscapeDataString(runId.Trim()) + "/events";
        if (seed.HasValue) path += "?seed=" + seed.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var uri = BuildEndpoint(baseUrl, path);
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        try
        {
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            return await PlaybackEventLog.LoadAsync(stream, horizon, progress, cancellationToken).ConfigureAwait(false);
        }
        catch (SimEventFormatException ex)
        {
            throw new SimRunClientException("The event log from the simulation server is invalid: " + ex.Message, innerException: ex);
        }
        catch (IOException ex)
        {
            throw new SimRunClientException("Reading the event log from the simulation server failed: " + ex.Message, innerException: ex);
        }
    }

    public async Task<ScenarioV1> GetScenarioAsync(string baseUrl, string scenarioId, CancellationToken cancellationToken = default)
    {
        RequireId(scenarioId, "scenario id");
        var uri = BuildEndpoint(baseUrl, "scenarios/" + Uri.EscapeDataString(scenarioId.Trim()));
        using var response = await SendAsync(uri, cancellationToken).ConfigureAwait(false);
        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
            throw new SimRunClientException("The simulation server returned an empty scenario document.");
        try
        {
            return ScenarioV1Json.Parse(body);
        }
        catch (InvalidDataException ex)
        {
            throw new SimRunClientException("The simulation server returned an invalid scenario: " + ex.Message, innerException: ex);
        }
    }

    private static void RequireId(string? value, string label)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new SimRunClientException($"Enter a {label} first.");
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, CancellationToken cancellationToken)
    {
        HttpResponseMessage response;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SimRunClientException($"The simulation server at {uri.GetLeftPart(UriPartial.Authority)} did not respond in time.");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new SimRunClientException($"Could not reach the simulation server at {uri.GetLeftPart(UriPartial.Authority)}: {ex.Message}", innerException: ex);
        }

        if (!response.IsSuccessStatusCode)
        {
            string body = "";
            try
            {
                body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Ignore body read failures on error responses.
            }
            var status = response.StatusCode;
            response.Dispose();
            throw new SimRunClientException(DescribeError(status, body), (int)status);
        }
        return response;
    }

    private static string DescribeError(System.Net.HttpStatusCode status, string? body)
    {
        int code = (int)status;
        string? errorCode = null, message = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    if (document.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String)
                        errorCode = e.GetString();
                    if (document.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                        message = m.GetString();
                }
            }
            catch (JsonException)
            {
                // Non-JSON error body.
            }
        }
        string prefix = $"Sim server error {code} ({status})";
        if (!string.IsNullOrEmpty(errorCode)) prefix += $" {errorCode}";
        if (!string.IsNullOrEmpty(message)) return prefix + ": " + message;
        string snippet = (body ?? "").Trim();
        if (snippet.Length > 200) snippet = snippet.Substring(0, 200) + "…";
        return snippet.Length > 0 ? prefix + ": " + snippet : prefix + ".";
    }
}
