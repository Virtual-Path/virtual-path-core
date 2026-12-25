using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Services;

/// <summary>
/// Standalone JSON persistence for a <see cref="PlantLayout"/>: camelCase properties, compact
/// <c>[x, y, z]</c> / <c>[width, depth]</c> arrays and Scenario v1 units (mm, degrees, Y-up).
/// The same document is embedded under <c>PlantLayout</c> in <c>.vpproj</c> files via <see cref="ProjectService"/>.
/// </summary>
public static class PlantLayoutJson
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    public static JsonSerializerOptions CreateOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static string Serialize(PlantLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return JsonSerializer.Serialize(layout, Options);
    }

    public static PlantLayout Deserialize(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The plant layout JSON is empty.");
        var layout = JsonSerializer.Deserialize<PlantLayout>(json, Options)
                     ?? throw new InvalidDataException("The plant layout JSON is empty or invalid.");
        layout.Normalize();
        return layout;
    }

    public static PlantLayout Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Plant layout file not found.", path);
        return Deserialize(File.ReadAllText(path));
    }

    public static void Save(string path, PlantLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        string? directory = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(path, Serialize(layout), new UTF8Encoding(false));
    }
}
