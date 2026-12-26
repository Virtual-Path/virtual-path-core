using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Scenario;

namespace VirtualPathCore.Services;

/// <summary>
/// Reader / writer for the <c>virtual-path-sim</c> Scenario v1 JSON contract (camelCase, exact schema
/// strings, null optionals omitted, unknown properties rejected to mirror <c>additionalProperties: false</c>).
/// The canonical fixtures live in <c>virtual-path-sim/contracts/examples</c> and are copied into the test
/// output under <c>contracts/</c>.
/// </summary>
public static class ScenarioV1Json
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static JsonSerializerOptions CreateOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static ScenarioV1 Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The scenario JSON is empty.");
        if (json[0] == '\uFEFF') json = json.Substring(1);

        ScenarioV1 scenario;
        try
        {
            scenario = JsonSerializer.Deserialize<ScenarioV1>(json, Options)
                       ?? throw new InvalidDataException("The scenario JSON is empty or invalid.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("The scenario JSON is not a valid Scenario v1 document: " + ex.Message, ex);
        }
        scenario.Normalize();
        return scenario;
    }

    public static string Serialize(ScenarioV1 scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        return JsonSerializer.Serialize(scenario, Options);
    }

    public static ScenarioV1 Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Scenario file not found.", path);
        return Parse(File.ReadAllText(path));
    }

    public static void Save(string path, ScenarioV1 scenario)
    {
        ArgumentNullException.ThrowIfNull(scenario);
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, Serialize(scenario), new UTF8Encoding(false));
    }
}
