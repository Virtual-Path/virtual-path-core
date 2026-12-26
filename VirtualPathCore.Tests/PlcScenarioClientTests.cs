using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Plc;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlcScenarioClientTests
{
    private const string ExamplesJson = """
        [ { "id": "closed-loop-cylinder-sort", "name": "闭环气缸", "description": "demo", "durationMs": 1000,
            "scanCycleMs": 10, "rungCount": 13, "eventCount": 1 } ]
        """;

    private const string ExampleDocumentJson = """
        { "schemaVersion": "1.0", "name": "closed-loop", "durationMs": 100, "scanCycleMs": 10,
          "program": { "id": "p", "rungs": [ { "id": "r1" } ] },
          "plant": { "seed": 1, "devices": [
            { "id": "cyl1", "kind": "CYLINDER", "extendOutput": "Q0.1", "extendedInput": "I0.2",
              "retractedInput": "I0.1", "strokeMs": 100 } ] } }
        """;

    private const string RunResultJson = """
        { "schemaVersion": "1.0", "name": "closed-loop", "durationMs": 100, "scanCycleMs": 10, "scanCount": 11,
          "outputs": { "Q0.0": false }, "inputs": { "I0.1": true }, "memoryBits": {},
          "timers": [], "counters": [], "outputStats": [ { "address": "Q0.0", "transitions": 0, "onMs": 0 } ],
          "plantStats": [ { "deviceId": "cyl1", "kind": "CYLINDER", "state": "RETRACTED",
                            "extendCount": 0, "retractCount": 0, "movingMs": 0, "stalledMs": 0 } ],
          "kpis": { "cylindersExtended": 0, "cylindersRetracted": 0, "cylinderMovingMs": 0, "cylinderStalledMs": 0,
                    "inspections": 0, "passed": 0, "rejected": 0, "visionBusyMs": 0, "partsDetected": 0,
                    "conveyorRunningMs": 0 },
          "trace": [ { "tMs": 0, "kind": "PLANT", "address": "cyl1", "value": "RETRACTED" } ] }
        """;

    private sealed class RecordedRequest
    {
        public HttpMethod Method { get; init; } = HttpMethod.Get;
        public Uri Uri { get; init; } = null!;
        public string Body { get; init; } = "";
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, string, HttpResponseMessage> _responder;

        public StubHandler(Func<HttpRequestMessage, string, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        public List<RecordedRequest> Requests { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest { Method = request.Method, Uri = request.RequestUri!, Body = body });
            return _responder(request, body);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
        => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static PlcScenarioClient Client(StubHandler handler) => new(new HttpClient(handler));

    [Fact]
    public async Task GetExamplesAsync_CallsPlcExamplesEndpointAndParsesSummaries()
    {
        var handler = new StubHandler((_, _) => Json(ExamplesJson));
        var examples = await Client(handler).GetExamplesAsync("http://localhost:8090");

        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("http://localhost:8090/api/v1/plc/examples", request.Uri.ToString());
        PlcExampleSummary summary = Assert.Single(examples);
        Assert.Equal("closed-loop-cylinder-sort", summary.Id);
        Assert.Equal(13, summary.RungCount);
    }

    [Fact]
    public async Task RunExampleAsync_GetsDocumentThenPostsTheSameJsonToRun()
    {
        var handler = new StubHandler((request, _) =>
        {
            if (request.Method == HttpMethod.Get)
                return Json(ExampleDocumentJson);
            return Json(RunResultJson);
        });
        PlcExampleRun example = await Client(handler).RunExampleAsync("http://localhost:8090/api/v1", "closed-loop-cylinder-sort");

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal(HttpMethod.Get, handler.Requests[0].Method);
        Assert.Equal("http://localhost:8090/api/v1/plc/examples/closed-loop-cylinder-sort", handler.Requests[0].Uri.ToString());
        Assert.Equal(HttpMethod.Post, handler.Requests[1].Method);
        Assert.Equal("http://localhost:8090/api/v1/plc/scenarios/run", handler.Requests[1].Uri.ToString());
        Assert.Equal(ExampleDocumentJson, handler.Requests[1].Body);

        Assert.Equal("closed-loop", example.Document.Name);
        PlcDeviceDocument device = Assert.Single(example.Document.Devices);
        Assert.True(device.IsCylinder);
        Assert.Equal("closed-loop", example.Result.Name);
        Assert.Equal(0, example.Result.PlantStats.Single().ExtendCount);
        Assert.Single(example.Result.Trace);
    }

    [Fact]
    public async Task RunScenarioAsync_PostsRawDocumentAndParsesResult()
    {
        var handler = new StubHandler((_, _) => Json(RunResultJson));
        PlcRunResult result = await Client(handler).RunScenarioAsync("http://localhost:8090", ExampleDocumentJson);

        RecordedRequest request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal("http://localhost:8090/api/v1/plc/scenarios/run", request.Uri.ToString());
        Assert.Equal(ExampleDocumentJson, request.Body);
        Assert.Contains("\"scanCycleMs\": 10", request.Body);
        Assert.Equal(11, result.ScanCount);
        Assert.True(result.Inputs["I0.1"]);
    }

    [Fact]
    public async Task InvalidScenario_SurfacesMessageDetailsAndStatusCode()
    {
        var handler = new StubHandler((_, _) => Json(
            """{ "error": "INVALID_PLC_SCENARIO", "message": "PLC scenario validation failed.", "details": ["program.rungs[0].conditions[0].address: bad", "events[0].atMs: bad"] }""",
            HttpStatusCode.BadRequest));
        PlcScenarioClientException ex = await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(handler).RunScenarioAsync("http://localhost:8090", "{}"));

        Assert.Equal(400, ex.StatusCode);
        Assert.Contains("PLC scenario validation failed.", ex.Message);
        Assert.Contains("program.rungs[0].conditions[0].address: bad", ex.Message);
        Assert.Contains("events[0].atMs: bad", ex.Message);
    }

    [Fact]
    public async Task TransportFailure_IsWrappedWithBaseUrl()
    {
        var handler = new StubHandler((_, _) => throw new HttpRequestException("connection refused"));
        PlcScenarioClientException ex = await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(handler).GetExamplesAsync("http://localhost:8090"));

        Assert.Null(ex.StatusCode);
        Assert.Contains("Cannot reach the PLC simulation server", ex.Message);
        Assert.Contains("http://localhost:8090", ex.Message);
        Assert.Contains("connection refused", ex.Message);
    }

    [Fact]
    public async Task EmptyOrInvalidResponses_AreRejected()
    {
        var empty = new StubHandler((_, _) => Json(""));
        PlcScenarioClientException ex = await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(empty).RunScenarioAsync("http://localhost:8090", "{}"));
        Assert.Contains("empty response", ex.Message);

        var badPayload = new StubHandler((_, _) => Json("not json"));
        await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(badPayload).RunScenarioAsync("http://localhost:8090", "{}"));
        await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(badPayload).GetExamplesAsync("http://localhost:8090"));
    }

    [Fact]
    public async Task InvalidBaseUrlOrBlankExampleId_FailsBeforeSending()
    {
        var handler = new StubHandler((_, _) => Json(ExamplesJson));
        PlcScenarioClientException badUrl = await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(handler).GetExamplesAsync("localhost:8090"));
        Assert.Contains("simulation server URL", badUrl.Message);
        Assert.Empty(handler.Requests);

        await Assert.ThrowsAsync<PlcScenarioClientException>(
            () => Client(handler).RunExampleAsync("http://localhost:8090", "  "));
        Assert.Empty(handler.Requests);
    }
}
