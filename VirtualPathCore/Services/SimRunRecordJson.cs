using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Playback;

namespace VirtualPathCore.Services;

/// <summary>
/// Reader / writer for the <c>virtual-path-sim</c> run record JSON (<c>run.json</c>, returned by
/// <c>GET /api/v1/sim-runs/{runId}</c>). Property names are camelCase like the Java record components;
/// unknown properties are ignored so newer sim versions with additive fields still load.
/// </summary>
public static class SimRunRecordJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static JsonSerializerOptions CreateOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static SimRunRecord Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The simulation run record JSON is empty.");
        if (json[0] == '\uFEFF') json = json.Substring(1);

        SimRunRecord? record;
        try
        {
            record = JsonSerializer.Deserialize<SimRunRecord>(json, Options);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The simulation run record is not valid JSON: " + ex.Message, ex);
        }
        if (record == null)
            throw new InvalidDataException("The simulation run record is empty or invalid.");
        return record;
    }

    public static string Serialize(SimRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        return JsonSerializer.Serialize(record, Options);
    }

    public static SimRunRecord Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Simulation run record not found.", path);
        return Parse(File.ReadAllText(path));
    }

    public static void Save(string path, SimRunRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, Serialize(record), new UTF8Encoding(false));
    }
}
