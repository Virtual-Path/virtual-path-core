using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Models;

/// <summary>Serializable project document. Version 2 stores the scene graph.</summary>
public class ProjectData
{
    public int Version { get; set; } = 2;
    public string Name { get; set; } = "New Project";
    public string Description { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastModified { get; set; } = DateTime.Now;
    public List<ProjectObjectData> Objects { get; set; } = new();
    public List<ProjectKeyframeData> Keyframes { get; set; } = new();
    public List<ProjectMeasurementData> Measurements { get; set; } = new();

    /// <summary>Procedural scene-building node graph (optional; older projects omit it).</summary>
    public GraphDocument? SceneGraph { get; set; }

    /// <summary>Event/flow visual script driving objects while playing (optional).</summary>
    public GraphDocument? LogicGraph { get; set; }

    /// <summary>Scene-wide lighting rig (optional; generated scenes store their key/fill lights here).</summary>
    public ProjectLightingData? Lighting { get; set; }

    /// <summary>Optional plant hierarchy (zones, lines, stations, equipment) stored in newer projects; omitted when absent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PlantLayout? PlantLayout { get; set; }
}

public class ProjectLightingData
{
    public float AmbientIntensity { get; set; } = 1f;
    public float[] AmbientColor { get; set; } = new[] { 0.03f, 0.03f, 0.03f };
    public ProjectLightData? DirectionalLight { get; set; }
    public List<ProjectLightData> PointLights { get; set; } = new();
    public List<ProjectLightData> SpotLights { get; set; } = new();
}

public class ProjectMeasurementData
{
    public float[] A { get; set; } = new[] { 0f, 0f, 0f };
    public float[] B { get; set; } = new[] { 0f, 0f, 0f };
}

public class ProjectKeyframeData
{
    public string ObjectPath { get; set; } = "";
    public double Time { get; set; }
    public float[] Position { get; set; } = new[] { 0f, 0f, 0f };
    public float[] Rotation { get; set; } = new[] { 0f, 0f, 0f, 1f };
    public float[] Scale { get; set; } = new[] { 1f, 1f, 1f };

    /// <summary>Channels keyed by this keyframe; null/empty means all three (legacy files).</summary>
    public string[]? Channels { get; set; }

    /// <summary>Easing curve name (Linear, EaseIn, EaseOut, EaseInOut, Step); null means Linear.</summary>
    public string? Easing { get; set; }
}

public class ProjectObjectData
{
    public string Name { get; set; } = "Object";
    public bool Active { get; set; } = true;
    public float[] Position { get; set; } = new[] { 0f, 0f, 0f };
    public float[] Rotation { get; set; } = new[] { 0f, 0f, 0f, 1f };
    public float[] Scale { get; set; } = new[] { 1f, 1f, 1f };
    public ProjectMeshData? Mesh { get; set; }
    public ProjectMaterialData? Material { get; set; }
    public ProjectLightData? Light { get; set; }
    public ParametricPrimitive? Parametric { get; set; }
    public List<ProjectObjectData> Children { get; set; } = new();
}

public class ProjectMeshData
{
    public float[] Positions { get; set; } = Array.Empty<float>();
    public float[] Normals { get; set; } = Array.Empty<float>();
    public float[] Tangents { get; set; } = Array.Empty<float>();
    public float[] Bitangents { get; set; } = Array.Empty<float>();
    public float[] Colors { get; set; } = Array.Empty<float>();
    public float[] TexCoords { get; set; } = Array.Empty<float>();
    public uint[] Indices { get; set; } = Array.Empty<uint>();
}

public class ProjectMaterialData
{
    public string Name { get; set; } = "Default";
    public float[] Albedo { get; set; } = new[] { 1f, 1f, 1f, 1f };
    public float Metallic { get; set; }
    public float Roughness { get; set; } = 1f;
    public float[] Emissive { get; set; } = new[] { 0f, 0f, 0f };
    public float EmissiveIntensity { get; set; }
    public int Detail { get; set; }
    public float DetailScale { get; set; } = 1f;
    public string? AlbedoMapPath { get; set; }
    public string? NormalMapPath { get; set; }
}

public class ProjectLightData
{
    public string Type { get; set; } = "Directional";
    public string Name { get; set; } = "Light";
    public bool Enabled { get; set; } = true;
    public float[] Color { get; set; } = new[] { 1f, 1f, 1f };
    public float Intensity { get; set; } = 1f;
    public float[] Direction { get; set; } = new[] { 0f, -1f, 0f };
    public float[] Position { get; set; } = new[] { 0f, 0f, 0f };
    public float Constant { get; set; } = 1f;
    public float Linear { get; set; } = 0.09f;
    public float Quadratic { get; set; } = 0.032f;
    public float Distance { get; set; } = 100f;
    public float CutOff { get; set; } = 0.218f;
    public float OuterCutOff { get; set; } = 0.262f;
    public bool CastShadows { get; set; } = true;
    public float ShadowStrength { get; set; } = 1f;
}
