using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using VirtualPathCore.Models.Plc;

namespace VirtualPathCore.Services;

/// <summary>
/// Parsers for the <c>virtual-path-sim</c> PLC simulator JSON payloads: example summaries
/// (<c>GET /api/v1/plc/examples</c>), scenario documents (<c>GET /api/v1/plc/examples/{id}</c>) and run
/// results (<c>POST /api/v1/plc/scenarios/run</c>). Pure and UI-free so they can be unit tested.
/// </summary>
public static class PlcScenarioJson
{
    private static readonly JsonSerializerOptions DocumentOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>Parses a PLC scenario document; throws <see cref="InvalidDataException"/> on malformed JSON.</summary>
    public static PlcScenarioDocument ParseDocument(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The PLC scenario document is empty.");
        try
        {
            PlcScenarioDocument? document = JsonSerializer.Deserialize<PlcScenarioDocument>(json, DocumentOptions);
            if (document == null)
                throw new InvalidDataException("The PLC scenario document is empty.");
            return document;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid PLC scenario JSON: " + ex.Message, ex);
        }
    }

    /// <summary>Parses the example listing returned by <c>GET /api/v1/plc/examples</c>.</summary>
    public static IReadOnlyList<PlcExampleSummary> ParseExamples(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The PLC example listing is empty.");
        try
        {
            using var document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("The PLC example listing must be a JSON array.");
            var summaries = new List<PlcExampleSummary>();
            foreach (JsonElement item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;
                string id = GetString(item, "id");
                if (string.IsNullOrWhiteSpace(id))
                    continue;
                summaries.Add(new PlcExampleSummary(
                    id,
                    GetString(item, "name"),
                    GetString(item, "description"),
                    GetDouble(item, "durationMs"),
                    GetDouble(item, "scanCycleMs", 10.0),
                    GetInt(item, "rungCount"),
                    GetInt(item, "eventCount")));
            }
            return summaries;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid PLC example listing JSON: " + ex.Message, ex);
        }
    }

    /// <summary>Parses the result of <c>POST /api/v1/plc/scenarios/run</c>.</summary>
    public static PlcRunResult ParseRunResult(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The PLC run result is empty.");
        try
        {
            using var document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("The PLC run result must be a JSON object.");

            var outputs = ReadBoolMap(root, "outputs");
            var inputs = ReadBoolMap(root, "inputs");
            var memoryBits = ReadBoolMap(root, "memoryBits");

            var timers = new List<PlcTimerState>();
            if (root.TryGetProperty("timers", out JsonElement timersElement) && timersElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in timersElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    string name = GetString(item, "name");
                    if (name.Length == 0)
                        continue;
                    timers.Add(new PlcTimerState(
                        name,
                        GetString(item, "kind"),
                        GetString(item, "outputAddress"),
                        GetDouble(item, "presetMs"),
                        GetDouble(item, "elapsedMs"),
                        GetBool(item, "done")));
                }
            }

            var counters = new List<PlcCounterState>();
            if (root.TryGetProperty("counters", out JsonElement countersElement) && countersElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in countersElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    string name = GetString(item, "name");
                    if (name.Length == 0)
                        continue;
                    counters.Add(new PlcCounterState(
                        name,
                        GetString(item, "outputAddress"),
                        GetInt(item, "preset"),
                        item.TryGetProperty("resetAddress", out JsonElement reset) && reset.ValueKind == JsonValueKind.String
                            ? reset.GetString()
                            : null,
                        GetInt(item, "count"),
                        GetBool(item, "done")));
                }
            }

            var outputStats = new List<PlcOutputStats>();
            if (root.TryGetProperty("outputStats", out JsonElement statsElement) && statsElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in statsElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    string address = GetString(item, "address");
                    if (address.Length == 0)
                        continue;
                    outputStats.Add(new PlcOutputStats(address, GetInt(item, "transitions"), GetDouble(item, "onMs")));
                }
            }

            var plantStats = new List<PlcPlantStat>();
            if (root.TryGetProperty("plantStats", out JsonElement plantElement) && plantElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in plantElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    string deviceId = GetString(item, "deviceId");
                    if (deviceId.Length == 0)
                        continue;
                    plantStats.Add(new PlcPlantStat(
                        deviceId,
                        GetString(item, "kind"),
                        GetString(item, "state"),
                        GetNullableInt(item, "extendCount"),
                        GetNullableInt(item, "retractCount"),
                        GetNullableDouble(item, "movingMs"),
                        GetNullableDouble(item, "stalledMs"),
                        GetNullableInt(item, "inspections"),
                        GetNullableInt(item, "passCount"),
                        GetNullableInt(item, "ngCount"),
                        GetNullableDouble(item, "yieldRate"),
                        GetNullableDouble(item, "busyMs"),
                        GetNullableInt(item, "partsDetected"),
                        GetNullableDouble(item, "runningMs")));
                }
            }

            PlcKpis? kpis = null;
            if (root.TryGetProperty("kpis", out JsonElement kpisElement) && kpisElement.ValueKind == JsonValueKind.Object)
            {
                kpis = new PlcKpis(
                    GetInt(kpisElement, "cylindersExtended"),
                    GetInt(kpisElement, "cylindersRetracted"),
                    GetDouble(kpisElement, "cylinderMovingMs"),
                    GetDouble(kpisElement, "cylinderStalledMs"),
                    GetInt(kpisElement, "inspections"),
                    GetInt(kpisElement, "passed"),
                    GetInt(kpisElement, "rejected"),
                    GetNullableDouble(kpisElement, "yieldRate"),
                    GetDouble(kpisElement, "visionBusyMs"),
                    GetInt(kpisElement, "partsDetected"),
                    GetDouble(kpisElement, "conveyorRunningMs"));
            }

            var trace = new List<PlcTraceEvent>();
            if (root.TryGetProperty("trace", out JsonElement traceElement) && traceElement.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in traceElement.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                        continue;
                    double tMs = GetDouble(item, "tMs");
                    string kind = GetString(item, "kind");
                    string address = GetString(item, "address");
                    if (address.Length == 0)
                        continue;
                    if (!item.TryGetProperty("value", out JsonElement value))
                    {
                        trace.Add(new PlcTraceEvent(tMs, kind, address, PlcTraceValueKind.None, false, null, 0.0));
                    }
                    else if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        trace.Add(PlcTraceEvent.Bit(tMs, kind, address, value.GetBoolean()));
                    }
                    else if (value.ValueKind == JsonValueKind.String)
                    {
                        trace.Add(PlcTraceEvent.Text(tMs, kind, address, value.GetString() ?? ""));
                    }
                    else if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double number))
                    {
                        trace.Add(PlcTraceEvent.Number(tMs, kind, address, number));
                    }
                    else
                    {
                        trace.Add(new PlcTraceEvent(tMs, kind, address, PlcTraceValueKind.None, false, null, 0.0));
                    }
                }
            }

            return new PlcRunResult(
                GetString(root, "schemaVersion"),
                GetString(root, "name"),
                GetDouble(root, "durationMs"),
                GetDouble(root, "scanCycleMs", 10.0),
                GetInt(root, "scanCount"),
                outputs,
                inputs,
                memoryBits,
                timers,
                counters,
                outputStats,
                plantStats,
                kpis,
                trace);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Invalid PLC run result JSON: " + ex.Message, ex);
        }
    }

    private static Dictionary<string, bool> ReadBoolMap(JsonElement root, string propertyName)
    {
        var map = new Dictionary<string, bool>(StringComparer.Ordinal);
        if (!root.TryGetProperty(propertyName, out JsonElement element) || element.ValueKind != JsonValueKind.Object)
            return map;
        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                map[property.Name] = property.Value.GetBoolean();
        }
        return map;
    }

    private static string GetString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
            return "";
        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.GetRawText(),
            _ => ""
        };
    }

    private static bool GetBool(JsonElement element, string name)
        => element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.True;

    private static double GetDouble(JsonElement element, string name, double fallback = 0.0)
    {
        if (!element.TryGetProperty(name, out JsonElement value))
            return fallback;
        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double result) ? result : fallback;
    }

    private static double? GetNullableDouble(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            return null;
        return value.TryGetDouble(out double result) ? result : null;
    }

    private static int GetInt(JsonElement element, string name, int fallback = 0)
        => GetNullableInt(element, name) ?? fallback;

    private static int? GetNullableInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.Number)
            return null;
        if (value.TryGetInt32(out int intValue))
            return intValue;
        return value.TryGetDouble(out double doubleValue) ? (int)Math.Round(doubleValue) : null;
    }
}
