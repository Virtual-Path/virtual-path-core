using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class SimRunClientTests
{
    private const string EventsNdjson =
        "{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}\n" +
        "{\"t\":8,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"idle\"}\n";

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _responder;
        public List<Uri> Requests { get; } = new();

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
        {
            _responder = responder;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_responder(request));
        }
    }

    private static HttpResponseMessage TextResponse(string body, HttpStatusCode status = HttpStatusCode.OK, string mediaType = "application/json")
        => new(status) { Content = new StringContent(body, Encoding.UTF8, mediaType) };

    private sealed class CollectingProgress : IProgress<int>
    {
        public List<int> Values { get; } = new();
        public void Report(int value) => Values.Add(value);
    }

    [Theory]
    [InlineData("http://localhost:8090", "sim-runs/run_1", "http://localhost:8090/api/v1/sim-runs/run_1")]
    [InlineData("http://localhost:8090/", "sim-runs/run_1", "http://localhost:8090/api/v1/sim-runs/run_1")]
    [InlineData("http://localhost:8090/api/v1", "sim-runs/run_1", "http://localhost:8090/api/v1/sim-runs/run_1")]
    [InlineData("http://localhost:8090/api/v1/", "/sim-runs/run_1", "http://localhost:8090/api/v1/sim-runs/run_1")]
    [InlineData("  https://sim.example.com/vp/API/V1  ", "sim-runs/run_1/events?seed=7", "https://sim.example.com/vp/api/v1/sim-runs/run_1/events?seed=7")]
    public void BuildEndpoint_NormalisesBaseUrl(string baseUrl, string path, string expected)
    {
        Assert.Equal(expected, SimRunClient.BuildEndpoint(baseUrl, path).ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("localhost:8090")]
    [InlineData("ftp://localhost:8090")]
    public void BuildEndpoint_InvalidBaseUrl_ThrowsSimRunClientException(string? baseUrl)
    {
        var ex = Assert.Throws<SimRunClientException>(() => SimRunClient.BuildEndpoint(baseUrl, "sim-runs/run_1"));
        Assert.Contains("simulation server URL", ex.Message);
        Assert.Null(ex.StatusCode);
    }

    [Fact]
    public async Task GetRunAsync_ParsesTheRunRecord_AndCallsTheRunEndpoint()
    {
        string fixture = File.ReadAllText(PlaybackTestData.FixturePath("sim-run-machining.json"));
        var handler = new StubHandler(_ => TextResponse(fixture));
        var client = new SimRunClient(new HttpClient(handler));

        var run = await client.GetRunAsync("http://sim.local:8090/", "run_a1b2c3d4e5f60718");

        Assert.Equal("run_a1b2c3d4e5f60718", run.RunId);
        Assert.Equal("scn_machining_cell", run.ScenarioId);
        Assert.Equal(2, run.Seeds.Count);
        Assert.Equal(0.755, run.Aggregate!.Stations.Single(s => s.StationId == "st_20").Utilization, 9);
        var uri = Assert.Single(handler.Requests);
        Assert.Equal("http://sim.local:8090/api/v1/sim-runs/run_a1b2c3d4e5f60718", uri.ToString());
    }

    [Fact]
    public async Task GetEventsAsync_StreamsNdjsonWithSeedQuery_AndReportsProgress()
    {
        var handler = new StubHandler(_ => TextResponse(EventsNdjson, HttpStatusCode.OK, "application/x-ndjson"));
        var client = new SimRunClient(new HttpClient(handler));
        var progress = new CollectingProgress();

        var log = await client.GetEventsAsync("http://sim.local:8090", "run_abc", 102, horizon: 60, progress: progress);

        Assert.Equal(2, log.EventCount);
        Assert.Equal(60.0, log.Duration, 9);
        Assert.Equal(8.0, log.MaxEventTime, 9);
        Assert.Equal("http://sim.local:8090/api/v1/sim-runs/run_abc/events?seed=102", Assert.Single(handler.Requests).ToString());
        Assert.Equal(2, progress.Values[^1]);

        // Without a seed the query string is omitted.
        handler.Requests.Clear();
        await client.GetEventsAsync("http://sim.local:8090/api/v1", "run_abc", null);
        Assert.Equal("http://sim.local:8090/api/v1/sim-runs/run_abc/events", Assert.Single(handler.Requests).ToString());
    }

    [Fact]
    public async Task GetScenarioAsync_ParsesScenarioV1()
    {
        string scenarioJson = File.ReadAllText(PlaybackTestData.FixturePath("scenario-machining.json"));
        var handler = new StubHandler(_ => TextResponse(scenarioJson));
        var client = new SimRunClient(new HttpClient(handler));

        var scenario = await client.GetScenarioAsync("http://sim.local:8090", "scn_machining_cell");

        Assert.Equal("scn_machining_cell", scenario.ScenarioId);
        Assert.Equal(4, scenario.Zones[0].Lines[0].Stations.Count);
        Assert.Equal("http://sim.local:8090/api/v1/scenarios/scn_machining_cell", Assert.Single(handler.Requests).ToString());
    }

    [Fact]
    public async Task HttpErrors_AreMappedToFriendlySimRunClientExceptions()
    {
        const string apiError = "{\"error\":\"RUN_NOT_FOUND\",\"message\":\"Simulation run 'run_x' was not found.\"}";
        var handler = new StubHandler(request =>
            request.RequestUri!.AbsolutePath.Contains("/events", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError) { Content = new StringContent("boom", Encoding.UTF8, "text/plain") }
                : TextResponse(apiError, HttpStatusCode.NotFound));
        var client = new SimRunClient(new HttpClient(handler));

        var runEx = await Assert.ThrowsAsync<SimRunClientException>(() => client.GetRunAsync("http://sim.local:8090", "run_x"));
        Assert.Equal(404, runEx.StatusCode);
        Assert.Contains("404", runEx.Message);
        Assert.Contains("RUN_NOT_FOUND", runEx.Message);
        Assert.Contains("was not found", runEx.Message);

        var eventsEx = await Assert.ThrowsAsync<SimRunClientException>(() => client.GetEventsAsync("http://sim.local:8090", "run_x", 1));
        Assert.Equal(500, eventsEx.StatusCode);
        Assert.Contains("500", eventsEx.Message);
        Assert.Contains("boom", eventsEx.Message);
    }

    [Fact]
    public async Task TransportFailure_AndInvalidPayloads_AreWrapped()
    {
        var throwing = new StubHandler(_ => throw new HttpRequestException("connection refused"));
        var unreachable = new SimRunClient(new HttpClient(throwing));
        var ex = await Assert.ThrowsAsync<SimRunClientException>(() => unreachable.GetRunAsync("http://sim.local:1", "run_x"));
        Assert.Null(ex.StatusCode);
        Assert.Contains("Could not reach the simulation server", ex.Message);

        var empty = new SimRunClient(new HttpClient(new StubHandler(_ => TextResponse(""))));
        var emptyEx = await Assert.ThrowsAsync<SimRunClientException>(() => empty.GetRunAsync("http://sim.local:8090", "run_x"));
        Assert.Contains("empty run record", emptyEx.Message);

        var invalid = new SimRunClient(new HttpClient(new StubHandler(_ => TextResponse("not json"))));
        var invalidEx = await Assert.ThrowsAsync<SimRunClientException>(() => invalid.GetRunAsync("http://sim.local:8090", "run_x"));
        Assert.Contains("invalid run record", invalidEx.Message);

        var badEvents = new SimRunClient(new HttpClient(new StubHandler(_ => TextResponse("{\"oops\":true}", HttpStatusCode.OK, "application/x-ndjson"))));
        var eventsEx = await Assert.ThrowsAsync<SimRunClientException>(() => badEvents.GetEventsAsync("http://sim.local:8090", "run_x", null));
        Assert.Contains("event log", eventsEx.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Line 1", eventsEx.Message);
    }

    [Fact]
    public async Task MissingIds_AreRejectedBeforeAnyRequest()
    {
        var handler = new StubHandler(_ => TextResponse("{}"));
        var client = new SimRunClient(new HttpClient(handler));

        await Assert.ThrowsAsync<SimRunClientException>(() => client.GetRunAsync("http://sim.local:8090", " "));
        await Assert.ThrowsAsync<SimRunClientException>(() => client.GetEventsAsync("http://sim.local:8090", "", 1));
        await Assert.ThrowsAsync<SimRunClientException>(() => client.GetScenarioAsync("http://sim.local:8090", ""));
        Assert.Empty(handler.Requests);
    }
}
