using System;
using System.Collections.Generic;
using System.IO;
using Silk.NET.Maths;
using VirtualPathCore.Models.Playback;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

/// <summary>Shared fixtures for the M3 playback tests.</summary>
internal static class PlaybackTestData
{
    public static string FixturePath(string fileName) => Path.Combine(AppContext.BaseDirectory, "contracts", fileName);

    /// <summary>Four stations on a straight line (x = 0, 10, 20, 30 m; y = 1 m) with routes p_A → all four, p_B → st_10, st_30.</summary>
    public static PlaybackLayout Layout4()
    {
        var stations = new[]
        {
            new PlaybackStation("st_10", "Lathe", new Vector3D<float>(0, 1, 0), 0),
            new PlaybackStation("st_20", "Machining center", new Vector3D<float>(10, 1, 0), 1),
            new PlaybackStation("st_30", "Washer", new Vector3D<float>(20, 1, 0), 2),
            new PlaybackStation("st_40", "Laser marker", new Vector3D<float>(30, 1, 0), 3)
        };
        var routes = new Dictionary<string, IReadOnlyList<string>>
        {
            ["p_A"] = new[] { "st_10", "st_20", "st_30", "st_40" },
            ["p_B"] = new[] { "st_10", "st_30" }
        };
        return new PlaybackLayout(stations, routes);
    }

    public static SimRunRecord LoadMachiningRun()
        => SimRunRecordJson.Load(FixturePath("sim-run-machining.json"));

    public static string EventLine(double t, string type, string entityId, string entityType, string? extra = null)
    {
        string json = "{\"t\":" + t.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
            + ",\"type\":\"" + type + "\",\"entityId\":\"" + entityId + "\",\"entityType\":\"" + entityType + "\"";
        if (!string.IsNullOrEmpty(extra)) json += "," + extra;
        return json + "}";
    }

    public static PlaybackEventLog Log(params string[] lines)
        => PlaybackEventLog.LoadText(string.Join("\n", lines));
}
