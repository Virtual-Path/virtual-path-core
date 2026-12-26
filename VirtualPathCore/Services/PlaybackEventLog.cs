using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using VirtualPathCore.Models.Playback;

namespace VirtualPathCore.Services;

/// <summary>Thrown when a line of a SimEvent v1 NDJSON log is malformed.</summary>
public sealed class SimEventFormatException : FormatException
{
    /// <summary>1-based physical line number in the source stream (0 when unknown).</summary>
    public long LineNumber { get; }

    /// <summary>The offending line (truncated to 400 characters).</summary>
    public string LineText { get; }

    public SimEventFormatException(string message, long lineNumber, string? lineText, Exception? inner = null)
        : base(lineNumber > 0 ? $"Line {lineNumber}: {message}" : message, inner)
    {
        LineNumber = lineNumber;
        LineText = lineText == null ? "" : lineText.Length <= 400 ? lineText : lineText.Substring(0, 400) + "…";
    }
}

/// <summary>
/// Streaming reader for SimEvent v1 NDJSON lines (<c>contracts/schemas/sim-event.v1.schema.json</c>).
/// Required fields (<c>t</c>, <c>type</c>, <c>entityId</c>, <c>entityType</c>) must be present and typed;
/// unknown top-level fields and unknown <c>data</c> entries are tolerated (the latter are preserved in
/// <see cref="SimEventData.Extra"/>). A low-cardinality string pool keeps repeated values (event type,
/// entity type, state, station / order / product ids) shared across events of a large log.
/// </summary>
public sealed class SimEventReader
{
    private readonly bool _useStringPool;
    private readonly Dictionary<string, string> _pool = new(StringComparer.Ordinal);

    public SimEventReader(bool useStringPool = true)
    {
        _useStringPool = useStringPool;
    }

    /// <summary>Parse one line without a shared string pool (convenience for tests and one-off lines).</summary>
    public static SimEvent Parse(string line) => new SimEventReader(useStringPool: false).ParseLine(line);

    public SimEvent ParseLine(string? line, long lineNumber = 0)
    {
        if (string.IsNullOrWhiteSpace(line))
            throw new SimEventFormatException("Event line is empty.", lineNumber, line);
        string text = line!;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(text);
        }
        catch (JsonException ex)
        {
            throw new SimEventFormatException("not valid JSON: " + ex.Message, lineNumber, text, ex);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new SimEventFormatException("event must be a JSON object.", lineNumber, text);

            double t = ReadRequiredTime(root, lineNumber, text);
            string type = Intern(ReadRequiredString(root, "type", lineNumber, text));
            string entityId = Intern(ReadRequiredString(root, "entityId", lineNumber, text));
            string entityType = Intern(ReadRequiredString(root, "entityType", lineNumber, text));

            string? state = ReadOptionalString(root, "state", lineNumber, text);
            string? orderId = ReadOptionalString(root, "orderId", lineNumber, text);
            string? productId = ReadOptionalString(root, "productId", lineNumber, text);
            string? stationId = ReadOptionalString(root, "stationId", lineNumber, text);

            SimEventData? data = null;
            if (root.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object)
                data = ReadData(dataElement);

            return new SimEvent(t, type, entityId, entityType, state, orderId == null ? null : Intern(orderId),
                productId == null ? null : Intern(productId), stationId == null ? null : Intern(stationId), data);
        }
    }

    private string Intern(string value)
    {
        if (!_useStringPool) return value;
        if (_pool.TryGetValue(value, out var existing)) return existing;
        _pool[value] = value;
        return value;
    }

    private static double ReadRequiredTime(JsonElement root, long lineNumber, string text)
    {
        if (!root.TryGetProperty("t", out var tElement))
            throw new SimEventFormatException("missing required field 't'.", lineNumber, text);
        if (tElement.ValueKind != JsonValueKind.Number || !tElement.TryGetDouble(out double t) || !double.IsFinite(t))
            throw new SimEventFormatException("field 't' must be a finite number.", lineNumber, text);
        if (t < 0)
            throw new SimEventFormatException("field 't' must be >= 0.", lineNumber, text);
        return t;
    }

    private static string ReadRequiredString(JsonElement root, string name, long lineNumber, string text)
    {
        if (!root.TryGetProperty(name, out var element))
            throw new SimEventFormatException($"missing required field '{name}'.", lineNumber, text);
        if (element.ValueKind != JsonValueKind.String)
            throw new SimEventFormatException($"field '{name}' must be a string.", lineNumber, text);
        string? value = element.GetString();
        if (string.IsNullOrWhiteSpace(value))
            throw new SimEventFormatException($"field '{name}' must not be empty.", lineNumber, text);
        return value!;
    }

    private static string? ReadOptionalString(JsonElement root, string name, long lineNumber, string text)
    {
        if (!root.TryGetProperty(name, out var element) || element.ValueKind == JsonValueKind.Null)
            return null;
        if (element.ValueKind != JsonValueKind.String)
            throw new SimEventFormatException($"field '{name}' must be a string when present.", lineNumber, text);
        return element.GetString();
    }

    private static SimEventData ReadData(JsonElement data)
    {
        string? jobId = null, reason = null, state = null;
        double? occupancy = null, capacity = null, unit = null, visit = null, cycleTime = null,
            produced = null, scrap = null, dueAt = null;
        bool? scrapped = null, onTime = null;
        Dictionary<string, string>? extra = null;

        foreach (var property in data.EnumerateObject())
        {
            var value = property.Value;
            switch (property.Name)
            {
                case "jobId":
                    jobId = value.ValueKind switch
                    {
                        JsonValueKind.String => value.GetString(),
                        JsonValueKind.Number => value.GetRawText(),
                        _ => jobId
                    };
                    break;
                case "occupancy": occupancy = ReadDataNumber(value) ?? occupancy; break;
                case "capacity": capacity = ReadDataNumber(value) ?? capacity; break;
                case "unit": unit = ReadDataNumber(value) ?? unit; break;
                case "visit": visit = ReadDataNumber(value) ?? visit; break;
                case "cycleTime": cycleTime = ReadDataNumber(value) ?? cycleTime; break;
                case "produced": produced = ReadDataNumber(value) ?? produced; break;
                case "scrap": scrap = ReadDataNumber(value) ?? scrap; break;
                case "dueAt": dueAt = ReadDataNumber(value) ?? dueAt; break;
                case "scrapped": scrapped = ReadDataBool(value) ?? scrapped; break;
                case "onTime": onTime = ReadDataBool(value) ?? onTime; break;
                case "reason": if (value.ValueKind == JsonValueKind.String) reason = value.GetString(); break;
                case "state": if (value.ValueKind == JsonValueKind.String) state = value.GetString(); break;
                default:
                    extra ??= new Dictionary<string, string>(StringComparer.Ordinal);
                    extra[property.Name] = value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : value.GetRawText();
                    break;
            }
        }

        return new SimEventData
        {
            JobId = jobId,
            Occupancy = occupancy,
            Capacity = capacity,
            Unit = unit,
            Visit = visit,
            Scrapped = scrapped,
            CycleTime = cycleTime,
            Produced = produced,
            Scrap = scrap,
            DueAt = dueAt,
            OnTime = onTime,
            Reason = reason,
            State = state,
            Extra = extra
        };
    }

    private static double? ReadDataNumber(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number) && double.IsFinite(number))
            return number;
        if (value.ValueKind == JsonValueKind.String &&
            double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) &&
            double.IsFinite(parsed))
            return parsed;
        return null;
    }

    private static bool? ReadDataBool(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.True) return true;
        if (value.ValueKind == JsonValueKind.False) return false;
        if (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out bool parsed)) return parsed;
        return null;
    }
}

/// <summary>
/// Immutable, playable simulation event log. Events are stored in non-decreasing <c>t</c> order; ties keep
/// their file order (stable). Parsing is streaming (one line at a time) and memory-lean.
/// <para>
/// <b>Ordering policy:</b> SimEvent v1 requires non-decreasing <c>t</c>. Logs that violate this are tolerated:
/// the log is stably sorted by <c>t</c> and <see cref="WasSorted"/> / <see cref="OutOfOrderCount"/> report it.
/// Structurally invalid lines (bad JSON, missing/invalid required fields, negative or non-finite <c>t</c>)
/// throw <see cref="SimEventFormatException"/> with the physical line number. Blank lines are ignored.
/// </para>
/// </summary>
public sealed class PlaybackEventLog
{
    private readonly SimEvent[] _events;

    private PlaybackEventLog(SimEvent[] events, int outOfOrderCount, double? explicitHorizon)
    {
        _events = events;
        OutOfOrderCount = outOfOrderCount;
        ExplicitHorizon = explicitHorizon;
        MaxEventTime = events.Length > 0 ? events[^1].T : 0.0;
    }

    /// <summary>Events ordered by non-decreasing <c>t</c> (stable for equal timestamps).</summary>
    public IReadOnlyList<SimEvent> Events => _events;

    public int EventCount => _events.Length;

    /// <summary>Number of adjacent time decreases seen while reading; 0 for a contract-conforming log.</summary>
    public int OutOfOrderCount { get; }

    /// <summary>True when out-of-order events were found and the log was stably sorted by <c>t</c>.</summary>
    public bool WasSorted => OutOfOrderCount > 0;

    /// <summary>Largest event timestamp (0 for an empty log).</summary>
    public double MaxEventTime { get; }

    /// <summary>Optional explicit horizon (for example the scenario / KPI horizon) used when it exceeds <see cref="MaxEventTime"/>.</summary>
    public double? ExplicitHorizon { get; }

    /// <summary>Total playback duration: the larger of the last event timestamp and the explicit horizon.</summary>
    public double Duration => Math.Max(MaxEventTime, ExplicitHorizon is { } horizon && double.IsFinite(horizon) && horizon > 0 ? horizon : 0.0);

    public static PlaybackEventLog Empty { get; } = new(Array.Empty<SimEvent>(), 0, null);

    /// <summary>Load an event log from a UTF-8 stream (left open after reading).</summary>
    public static PlaybackEventLog Load(Stream stream, double? horizon = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
        return Load(reader, horizon);
    }

    /// <summary>Load an event log from a text reader.</summary>
    public static PlaybackEventLog Load(TextReader reader, double? horizon = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var events = new List<SimEvent>();
        var parser = new SimEventReader();
        long lineNumber = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            events.Add(parser.ParseLine(line, lineNumber));
        }
        return Build(events, horizon);
    }

    /// <summary>Load an event log from an in-memory NDJSON string.</summary>
    public static PlaybackEventLog LoadText(string? ndjson, double? horizon = null)
    {
        if (string.IsNullOrEmpty(ndjson)) return new PlaybackEventLog(Array.Empty<SimEvent>(), 0, horizon);
        using var reader = new StringReader(ndjson);
        return Load(reader, horizon);
    }

    /// <summary>Stream-parse an event log without blocking on the whole file; reports the parsed event count periodically.</summary>
    public static async Task<PlaybackEventLog> LoadAsync(Stream stream, double? horizon = null, IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 65536, leaveOpen: true);
        var events = new List<SimEvent>();
        var parser = new SimEventReader();
        long lineNumber = 0;
        string? line;
        while ((line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false)) != null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lineNumber++;
            if (string.IsNullOrWhiteSpace(line)) continue;
            events.Add(parser.ParseLine(line, lineNumber));
            if (progress != null && events.Count % 5000 == 0)
                progress.Report(events.Count);
        }
        progress?.Report(events.Count);
        return Build(events, horizon);
    }

    /// <summary>
    /// Build a log from already parsed events. Events are ordered stably by <c>t</c> when needed;
    /// the input sequence is copied.
    /// </summary>
    public static PlaybackEventLog FromEvents(IEnumerable<SimEvent> events, double? horizon = null)
    {
        ArgumentNullException.ThrowIfNull(events);
        return Build(new List<SimEvent>(events), horizon);
    }

    private static PlaybackEventLog Build(List<SimEvent> events, double? horizon)
    {
        int outOfOrder = 0;
        for (int i = 1; i < events.Count; i++)
        {
            if (events[i].T < events[i - 1].T) outOfOrder++;
        }
        if (outOfOrder > 0)
        {
            // Stable sort by t: events with equal timestamps keep their file order.
            events = StableSortByTime(events);
        }
        return new PlaybackEventLog(events.ToArray(), outOfOrder, horizon);
    }

    private static List<SimEvent> StableSortByTime(List<SimEvent> events)
    {
        var indexed = new List<(SimEvent Event, int Index)>(events.Count);
        for (int i = 0; i < events.Count; i++)
            indexed.Add((events[i], i));
        indexed.Sort((a, b) =>
        {
            int byTime = a.Event.T.CompareTo(b.Event.T);
            return byTime != 0 ? byTime : a.Index.CompareTo(b.Index);
        });
        var result = new List<SimEvent>(indexed.Count);
        foreach (var item in indexed)
            result.Add(item.Event);
        return result;
    }
}
