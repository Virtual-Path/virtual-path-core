using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class PlaybackEventLogTests
{
    private static string FixturePath(string fileName) => Path.Combine(AppContext.BaseDirectory, "contracts", fileName);

    [Fact]
    public void LoadText_ContractExample_ParsesAllFieldsAndDataPayloads()
    {
        string text = File.ReadAllText(FixturePath("sim-events.ndjson"));
        var log = PlaybackEventLog.LoadText(text);

        Assert.Equal(13, log.EventCount);
        Assert.False(log.WasSorted);
        Assert.Equal(0, log.OutOfOrderCount);
        Assert.Equal(60.0, log.MaxEventTime, 9);
        Assert.Equal(60.0, log.Duration, 9);
        Assert.Null(log.ExplicitHorizon);

        var first = log.Events[0];
        Assert.Equal(0, first.T);
        Assert.Equal(SimEventTypes.ShiftChange, first.Type);
        Assert.Equal("shift_day", first.EntityId);
        Assert.Equal(SimEventEntityTypes.Shift, first.EntityType);
        Assert.Equal("on", first.Data!.State);

        var arrive = log.Events[1];
        Assert.Equal(SimEventTypes.JobArrive, arrive.Type);
        Assert.Equal("job_1", arrive.EntityId);
        Assert.Equal("wo_001", arrive.OrderId);
        Assert.Equal("p_A", arrive.ProductId);
        Assert.Equal("st_10", arrive.StationId);
        Assert.Null(arrive.Data); // the contract example has no data payload on job.arrive; data.unit is emitted by the kernel

        var down = log.Events.Single(e => e.Type == SimEventTypes.MachineState && e.State == "down");
        Assert.Equal(16, down.T);
        Assert.Equal("st_20", down.EntityId);
        Assert.Equal("vision lamp fault", down.Data!.Reason);
        Assert.Equal(PlaybackMachineState.Down, SimEvent.ParseState(down.State));

        var start = log.Events.Single(e => e.Type == SimEventTypes.JobStart);
        Assert.Equal(10, start.T);
        Assert.Equal("st_20", start.StationId);
        Assert.Equal("job_1", start.EntityId);

        var done = log.Events[^1];
        Assert.Equal(SimEventTypes.OrderDone, done.Type);
        Assert.Equal("wo_001", done.OrderId);
        Assert.Equal(1, done.Data!.Produced);
        Assert.Equal(0, done.Data.Scrap);
        Assert.Equal(60, done.T);
    }

    [Fact]
    public void LoadText_SyntheticLargeLog_StreamsLeanAndToleratesUnknownFieldsAndBlankLines()
    {
        const int count = 12000;
        var builder = new StringBuilder(count * 140);
        for (int i = 0; i < count; i++)
        {
            double t = i * 0.5;
            if (i % 3 == 0)
                builder.Append("{\"t\":").Append(t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(",\"type\":\"machine.state\",\"entityId\":\"st_").Append(10 + (i % 4) * 10)
                    .Append("\",\"entityType\":\"machine\",\"state\":\"processing\",\"unknownTopLevel\":{\"nested\":true}}");
            else if (i % 3 == 1)
                builder.Append("{\"t\":").Append(t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(",\"type\":\"job.start\",\"entityId\":\"job_").Append(i)
                    .Append("\",\"entityType\":\"job\",\"orderId\":\"wo_1\",\"productId\":\"p_A\",\"stationId\":\"st_10\",\"data\":{\"visit\":1,\"futureKey\":\"abc\",\"futureNumber\":7}}");
            else
                builder.Append("{\"t\":").Append(t.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))
                    .Append(",\"type\":\"buffer.push\",\"entityId\":\"st_10.in\",\"entityType\":\"buffer\",\"stationId\":\"st_10\",\"data\":{\"jobId\":\"job_1\",\"occupancy\":3,\"capacity\":8}}");
            builder.Append(i % 500 == 0 ? "\n\n   \n" : "\n");
        }

        var log = PlaybackEventLog.LoadText(builder.ToString());
        Assert.Equal(count, log.EventCount);
        Assert.False(log.WasSorted);
        Assert.Equal(0.0, log.Events[0].T);
        Assert.Equal((count - 1) * 0.5, log.Events[^1].T, 9);
        Assert.Equal((count - 1) * 0.5, log.Duration, 9);

        var startEvent = log.Events[1];
        Assert.Equal(SimEventTypes.JobStart, startEvent.Type);
        Assert.Equal(1, startEvent.Data!.Visit);
        Assert.Equal("abc", startEvent.Data.Extra!["futureKey"]);
        Assert.Equal("7", startEvent.Data.Extra["futureNumber"]);

        var pushEvent = log.Events[2];
        Assert.Equal("job_1", pushEvent.Data!.JobId);
        Assert.Equal(3, pushEvent.Data.Occupancy);
        Assert.Equal(8, pushEvent.Data.Capacity);
        Assert.Null(pushEvent.Data.Extra);

        Assert.Equal(SimEventTypes.MachineState, log.Events[3].Type);
        Assert.Equal(PlaybackMachineState.Processing, SimEvent.ParseState(log.Events[3].State));
    }

    [Fact]
    public void OutOfOrderEvents_AreToleratedByStableSortAndCounted()
    {
        string text = string.Join("\n",
            "{\"t\":5,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"processing\"}",
            "{\"t\":1,\"type\":\"job.arrive\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"stationId\":\"st_10\"}",
            "{\"t\":5,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"idle\"}",
            "{\"t\":3,\"type\":\"job.start\",\"entityId\":\"job_1\",\"entityType\":\"job\",\"stationId\":\"st_10\"}");

        var log = PlaybackEventLog.LoadText(text);

        Assert.True(log.WasSorted);
        Assert.Equal(2, log.OutOfOrderCount);
        Assert.Equal(new[] { 1.0, 3.0, 5.0, 5.0 }, log.Events.Select(e => e.T).ToArray());
        // Equal timestamps keep their file order: the idle event stays after the processing event.
        Assert.Equal(SimEventTypes.JobArrive, log.Events[0].Type);
        Assert.Equal(SimEventTypes.JobStart, log.Events[1].Type);
        Assert.Equal("processing", log.Events[2].State);
        Assert.Equal("idle", log.Events[3].State);
    }

    [Fact]
    public void EmptyAndBlankText_GivesEmptyLog_ExplicitHorizonExtendsDuration()
    {
        var empty = PlaybackEventLog.LoadText("\n  \n\r\n");
        Assert.Equal(0, empty.EventCount);
        Assert.Equal(0.0, empty.Duration);
        Assert.Equal(0.0, empty.MaxEventTime);

        var withHorizon = PlaybackEventLog.LoadText("", horizon: 3600);
        Assert.Equal(0, withHorizon.EventCount);
        Assert.Equal(3600.0, withHorizon.Duration);
        Assert.Equal(3600.0, withHorizon.ExplicitHorizon);

        // An explicit horizon shorter than the last event never truncates events.
        var log = PlaybackEventLog.LoadText("{\"t\":60,\"type\":\"shift.change\",\"entityId\":\"s\",\"entityType\":\"shift\"}", horizon: 10);
        Assert.Equal(60.0, log.Duration);
    }

    [Theory]
    [InlineData("not json", "not valid JSON")]
    [InlineData("{\"entityId\":\"st_10\",\"entityType\":\"machine\",\"type\":\"machine.state\"}", "missing required field 't'")]
    [InlineData("{\"t\":-1,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\"}", ">= 0")]
    [InlineData("{\"t\":\"5\",\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\"}", "finite number")]
    [InlineData("{\"t\":1,\"entityId\":\"st_10\",\"entityType\":\"machine\"}", "missing required field 'type'")]
    [InlineData("{\"t\":1,\"type\":\"machine.state\",\"entityType\":\"machine\"}", "missing required field 'entityId'")]
    [InlineData("{\"t\":1,\"type\":\"machine.state\",\"entityId\":\"\",\"entityType\":\"machine\"}", "must not be empty")]
    [InlineData("{\"t\":1,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":5}", "must be a string")]
    [InlineData("[1,2,3]", "JSON object")]
    public void MalformedLine_ThrowsSimEventFormatException(string line, string expectedFragment)
    {
        var ex = Assert.Throws<SimEventFormatException>(() => SimEventReader.Parse(line));
        Assert.Contains(expectedFragment, ex.Message);
    }

    [Fact]
    public void MalformedLine_ReportsPhysicalLineNumber_IncludingBlankLines()
    {
        string text = "\n{\"t\":1,\"type\":\"job.arrive\",\"entityId\":\"job_1\",\"entityType\":\"job\"}\n\n{oops}\n";
        var ex = Assert.Throws<SimEventFormatException>(() => PlaybackEventLog.LoadText(text));
        Assert.Equal(4, ex.LineNumber);
        Assert.StartsWith("Line 4:", ex.Message);
        Assert.Contains("oops", ex.LineText);
    }

    [Fact]
    public void UnknownMachineState_IsToleratedAndMappedToIdle()
    {
        var ev = SimEventReader.Parse("{\"t\":0,\"type\":\"machine.state\",\"entityId\":\"st_10\",\"entityType\":\"machine\",\"state\":\"warming-up\"}");
        Assert.Equal("warming-up", ev.State);
        Assert.Equal(PlaybackMachineState.Idle, SimEvent.ParseState(ev.State));
        Assert.Equal("processing", SimEvent.StateToken(PlaybackMachineState.Processing));
    }

    [Fact]
    public async Task LoadAsync_ReportsProgress_AndLeavesStreamOpen()
    {
        var builder = new StringBuilder();
        for (int i = 0; i < 11000; i++)
            builder.Append("{\"t\":").Append(i).Append(",\"type\":\"shift.change\",\"entityId\":\"s\",\"entityType\":\"shift\"}\n");
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(builder.ToString()));
        var reports = new List<int>();
        var progress = new InlineProgress(reports.Add);

        var log = await PlaybackEventLog.LoadAsync(stream, horizon: 20000, progress: progress);

        Assert.Equal(11000, log.EventCount);
        Assert.Equal(20000.0, log.Duration);
        Assert.True(stream.CanRead);
        Assert.Contains(5000, reports);
        Assert.Contains(10000, reports);
        Assert.Equal(11000, reports[^1]);
    }

    [Fact]
    public void FromEvents_CopiesAndStablySorts()
    {
        var a = new SimEvent(5, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "down");
        var b = new SimEvent(2, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "idle");
        var c = new SimEvent(5, SimEventTypes.MachineState, "st_10", SimEventEntityTypes.Machine, "processing");
        var input = new List<SimEvent> { a, b, c };

        var log = PlaybackEventLog.FromEvents(input);
        input.Clear();

        Assert.Equal(3, log.EventCount);
        Assert.True(log.WasSorted);
        Assert.Same(b, log.Events[0]);
        Assert.Same(a, log.Events[1]);
        Assert.Same(c, log.Events[2]);
    }

    private sealed class InlineProgress : IProgress<int>
    {
        private readonly Action<int> _report;
        public InlineProgress(Action<int> report) { _report = report; }
        public void Report(int value) => _report(value);
    }
}
