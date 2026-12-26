using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Plc;

namespace VirtualPathCore.Services;

/// <summary>Friendly error raised by <see cref="IPlcScenarioClient"/> (network, HTTP status or invalid payloads).</summary>
public sealed class PlcScenarioClientException : Exception
{
    /// <summary>HTTP status code when the server answered with an error status; null for transport / payload errors.</summary>
    public int? StatusCode { get; }

    public PlcScenarioClientException(string message, int? statusCode = null, Exception? innerException = null)
        : base(message, innerException)
    {
        StatusCode = statusCode;
    }
}

/// <summary>Data source for the PLC 3D simulation window: examples, example documents and run results from <c>virtual-path-sim</c>.</summary>
public interface IPlcScenarioClient
{
    /// <summary><c>GET {base}/api/v1/plc/examples</c> — built-in scenario summaries.</summary>
    Task<IReadOnlyList<PlcExampleSummary>> GetExamplesAsync(string baseUrl, CancellationToken cancellationToken = default);

    /// <summary><c>GET {base}/api/v1/plc/examples/{id}</c> then <c>POST {base}/api/v1/plc/scenarios/run</c> with the same document.</summary>
    Task<PlcExampleRun> RunExampleAsync(string baseUrl, string exampleId, CancellationToken cancellationToken = default);

    /// <summary><c>POST {base}/api/v1/plc/scenarios/run</c> with a raw scenario document.</summary>
    Task<PlcRunResult> RunScenarioAsync(string baseUrl, string scenarioJson, CancellationToken cancellationToken = default);
}

/// <summary>
/// HTTP client for the PLC scenario endpoints of <c>virtual-path-sim</c> (<c>/api/v1/plc/*</c>). The base URL may
/// be the service root (<c>http://localhost:8090</c>) or already include <c>/api/v1</c>; invalid scenario payloads
/// (<c>400 INVALID_PLC_SCENARIO</c>) surface the server message and the per-field <c>details</c> in the exception.
/// </summary>
public sealed class PlcScenarioClient : IPlcScenarioClient
{
    private static readonly HttpClient SharedHttpClient = new() { Timeout = TimeSpan.FromSeconds(30) };

    private readonly HttpClient _http;

    public PlcScenarioClient(HttpClient? httpClient = null)
    {
        _http = httpClient ?? SharedHttpClient;
    }

    public async Task<IReadOnlyList<PlcExampleSummary>> GetExamplesAsync(string baseUrl, CancellationToken cancellationToken = default)
    {
        string body = await SendAsync(HttpMethod.Get, baseUrl, "plc/examples", null, cancellationToken).ConfigureAwait(false);
        try
        {
            return PlcScenarioJson.ParseExamples(body);
        }
        catch (InvalidDataException ex)
        {
            throw new PlcScenarioClientException("The simulation server returned an invalid PLC example listing: " + ex.Message, innerException: ex);
        }
    }

    public async Task<PlcExampleRun> RunExampleAsync(string baseUrl, string exampleId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exampleId))
            throw new PlcScenarioClientException("Choose a PLC scenario example first.");
        string exampleJson = await SendAsync(HttpMethod.Get, baseUrl, "plc/examples/" + Uri.EscapeDataString(exampleId.Trim()),
            null, cancellationToken).ConfigureAwait(false);
        PlcScenarioDocument document;
        try
        {
            document = PlcScenarioJson.ParseDocument(exampleJson);
        }
        catch (InvalidDataException ex)
        {
            throw new PlcScenarioClientException("The simulation server returned an invalid PLC scenario document: " + ex.Message, innerException: ex);
        }
        PlcRunResult result = await RunScenarioAsync(baseUrl, exampleJson, cancellationToken).ConfigureAwait(false);
        return new PlcExampleRun(document, result);
    }

    public async Task<PlcRunResult> RunScenarioAsync(string baseUrl, string scenarioJson, CancellationToken cancellationToken = default)
    {
        string body = await SendAsync(HttpMethod.Post, baseUrl, "plc/scenarios/run", scenarioJson ?? "", cancellationToken).ConfigureAwait(false);
        try
        {
            return PlcScenarioJson.ParseRunResult(body);
        }
        catch (InvalidDataException ex)
        {
            throw new PlcScenarioClientException("The simulation server returned an invalid PLC run result: " + ex.Message, innerException: ex);
        }
    }

    private async Task<string> SendAsync(HttpMethod method, string baseUrl, string relativePath, string? jsonBody,
        CancellationToken cancellationToken)
    {
        Uri uri;
        try
        {
            uri = SimRunClient.BuildEndpoint(baseUrl, relativePath);
        }
        catch (SimRunClientException ex)
        {
            throw new PlcScenarioClientException(ex.Message, null, ex);
        }

        using var request = new HttpRequestMessage(method, uri);
        if (jsonBody != null)
            request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new PlcScenarioClientException(
                $"Cannot reach the PLC simulation server at '{(baseUrl ?? "").Trim()}': {ex.Message}", null, ex);
        }

        using (response)
        {
            string body;
            try
            {
                body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                throw new PlcScenarioClientException("Reading the response from the simulation server failed: " + ex.Message, null, ex);
            }

            if (!response.IsSuccessStatusCode)
                throw BuildHttpError(response, body);
            if (string.IsNullOrWhiteSpace(body))
                throw new PlcScenarioClientException("The simulation server returned an empty response.", (int)response.StatusCode);
            return body;
        }
    }

    private static PlcScenarioClientException BuildHttpError(HttpResponseMessage response, string body)
    {
        int status = (int)response.StatusCode;
        string? message = null;
        var details = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(body);
            JsonElement root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("message", out JsonElement messageElement) && messageElement.ValueKind == JsonValueKind.String)
                    message = messageElement.GetString();
                if (string.IsNullOrWhiteSpace(message)
                    && root.TryGetProperty("error", out JsonElement errorElement) && errorElement.ValueKind == JsonValueKind.String)
                    message = errorElement.GetString();
                if (root.TryGetProperty("details", out JsonElement detailsElement) && detailsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement item in detailsElement.EnumerateArray())
                    {
                        if (item.ValueKind == JsonValueKind.String)
                            details.Add(item.GetString() ?? "");
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON error body: fall through to the status description.
        }

        var builder = new StringBuilder();
        builder.Append(string.IsNullOrWhiteSpace(message) ? $"The simulation server returned HTTP {status}." : message);
        if (details.Count > 0)
            builder.Append(" (").Append(string.Join("; ", details)).Append(')');
        return new PlcScenarioClientException(builder.ToString(), status);
    }
}
