using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Plant;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Reads and writes .vpproj files. The file contains the whole scene graph
/// (objects, transforms, materials, meshes and lights) rather than only a list
/// of material presets.
/// </summary>
public static class ProjectService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public static void Save(string path, IReadOnlyList<SceneObjectViewModel> roots,
        AnimationService? animation = null, string? name = null,
        IReadOnlyList<ProjectMeasurementData>? measurements = null,
        GraphDocument? sceneGraph = null, GraphDocument? logicGraph = null,
        LightingData? lighting = null, PlantLayout? plantLayout = null)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var data = new ProjectData
        {
            Name = name ?? Path.GetFileNameWithoutExtension(path),
            LastModified = DateTime.Now
        };

        foreach (var root in roots)
            data.Objects.Add(ToData(root));

        if (animation != null)
        {
            var paths = new Dictionary<SceneObject, string>();
            for (int i = 0; i < roots.Count; i++)
                CollectPaths(roots[i], i.ToString(), paths);

            foreach (var pair in animation.Keyframes)
            {
                if (!paths.TryGetValue(pair.Key, out var objectPath))
                    continue;

                foreach (var frame in pair.Value)
                {
                    var channels = new List<string>(3);
                    if (frame.HasPosition) channels.Add(nameof(AnimationChannel.Position));
                    if (frame.HasRotation) channels.Add(nameof(AnimationChannel.Rotation));
                    if (frame.HasScale) channels.Add(nameof(AnimationChannel.Scale));

                    data.Keyframes.Add(new ProjectKeyframeData
                    {
                        ObjectPath = objectPath,
                        Time = frame.Time,
                        Position = new[] { frame.Position.X, frame.Position.Y, frame.Position.Z },
                        Rotation = new[] { frame.Rotation.X, frame.Rotation.Y, frame.Rotation.Z, frame.Rotation.W },
                        Scale = new[] { frame.Scale.X, frame.Scale.Y, frame.Scale.Z },
                        Channels = channels.ToArray(),
                        Easing = frame.Easing.ToString()
                    });
                }
            }
        }

        if (measurements != null)
            data.Measurements.AddRange(measurements);

        data.SceneGraph = sceneGraph?.Clone();
        data.LogicGraph = logicGraph?.Clone();
        data.Lighting = lighting == null ? null : ToData(lighting);
        data.PlantLayout = plantLayout?.Clone();

        File.WriteAllText(path, JsonSerializer.Serialize(data, JsonOptions));
    }

    /// <summary>Load the optional plant hierarchy saved in a project file (.vpproj).</summary>
    public static PlantLayout? LoadPlantLayout(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var data = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(path));
            var layout = data?.PlantLayout;
            layout?.Normalize();
            return layout;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Load the optional scene lighting rig saved in a project file.</summary>
    public static LightingData? LoadSceneLighting(string path)
    {
        if (!File.Exists(path)) return null;
        try
        {
            var data = JsonSerializer.Deserialize<ProjectData>(File.ReadAllText(path));
            return FromData(data?.Lighting);
        }
        catch
        {
            return null;
        }
    }

    private static ProjectLightingData ToData(LightingData lighting) => new()
    {
        AmbientIntensity = lighting.Ambient.Intensity,
        AmbientColor = new[] { lighting.Ambient.Color.X, lighting.Ambient.Color.Y, lighting.Ambient.Color.Z },
        DirectionalLight = ToData(lighting.DirectionalLight),
        PointLights = lighting.PointLights.Select(ToData).Where(l => l != null).Select(l => l!).ToList(),
        SpotLights = lighting.SpotLights.Select(ToData).Where(l => l != null).Select(l => l!).ToList()
    };

    private static LightingData? FromData(ProjectLightingData? data)
    {
        if (data == null) return null;
        var lighting = new LightingData();
        lighting.Ambient.Intensity = data.AmbientIntensity;
        lighting.Ambient.Color = ToVector3(data.AmbientColor, lighting.Ambient.Color);
        lighting.DirectionalLight = FromData(data.DirectionalLight) as DirectionalLight;
        foreach (var point in data.PointLights ?? new List<ProjectLightData>())
        {
            if (FromData(point) is PointLight light)
                lighting.PointLights.Add(light);
        }
        foreach (var spot in data.SpotLights ?? new List<ProjectLightData>())
        {
            if (FromData(spot) is SpotLight light)
                lighting.SpotLights.Add(light);
        }
        return lighting;
    }

    public static List<SceneObjectViewModel> Load(string path)
        => LoadWithKeyframes(path).Roots;

    public static (List<SceneObjectViewModel> Roots, List<ProjectKeyframeData> Keyframes) LoadWithKeyframes(string path)
    {
        var loaded = LoadWithMeasurements(path);
        return (loaded.Roots, loaded.Keyframes);
    }

    public static (List<SceneObjectViewModel> Roots, List<ProjectKeyframeData> Keyframes, List<ProjectMeasurementData> Measurements,
        GraphDocument? SceneGraph, GraphDocument? LogicGraph) LoadWithMeasurements(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Project file not found.", path);

        var json = File.ReadAllText(path);
        var data = JsonSerializer.Deserialize<ProjectData>(json)
                   ?? throw new InvalidDataException("The project file is empty or invalid.");

        var result = new List<SceneObjectViewModel>();
        foreach (var objectData in data.Objects ?? new List<ProjectObjectData>())
            result.Add(FromData(objectData));

        return (result, data.Keyframes ?? new List<ProjectKeyframeData>(),
            data.Measurements ?? new List<ProjectMeasurementData>(), data.SceneGraph, data.LogicGraph);
    }

    private static void CollectPaths(SceneObjectViewModel vm, string path, Dictionary<SceneObject, string> paths)
    {
        paths[vm.SceneObject] = path;
        for (int i = 0; i < vm.Children.Count; i++)
            CollectPaths(vm.Children[i], $"{path}/{i}", paths);
    }

    private static ProjectObjectData ToData(SceneObjectViewModel vm)
    {
        var obj = vm.SceneObject;
        var transform = obj.Transform;

        var data = new ProjectObjectData
        {
            Name = obj.Name,
            Active = obj.Active,
            Position = new[] { transform.Position.X, transform.Position.Y, transform.Position.Z },
            Rotation = new[] { transform.Rotation.X, transform.Rotation.Y, transform.Rotation.Z, transform.Rotation.W },
            Scale = new[] { transform.Scale.X, transform.Scale.Y, transform.Scale.Z },
            Mesh = obj.MeshBlueprint == null ? null : ToData(obj.MeshBlueprint),
            Material = obj.Material == null ? null : ToData(obj.Material),
            Light = ToData(obj.GetCustomProperty<Light>("Light")),
            Parametric = obj.GetCustomProperty<ParametricPrimitive>("Parametric")?.Clone()
        };

        foreach (var child in vm.Children)
            data.Children.Add(ToData(child));

        return data;
    }

    private static SceneObjectViewModel FromData(ProjectObjectData data)
    {
        var mesh = FromData(data.Mesh);
        var obj = mesh != null ? new SceneObject(mesh) : new SceneObject
        {
            Name = data.Name,
            Active = data.Active
        };

        if (mesh != null)
        {
            obj.Name = data.Name;
            obj.Active = data.Active;
        }

        var position = ToVector3(data.Position, Vector3D<float>.Zero);
        var rotation = ToQuaternion(data.Rotation);
        var scale = ToVector3(data.Scale, Vector3D<float>.One);
        obj.Transform.Position = position;
        obj.Transform.Rotation = rotation;
        obj.Transform.Scale = scale;

        obj.Material = FromData(data.Material);

        var light = FromData(data.Light);
        if (light != null)
            obj.SetCustomProperty("Light", light);

        if (data.Parametric != null)
        {
            var parametric = data.Parametric.Clone().Clamp();
            obj.SetCustomProperty("Parametric", parametric);
            // Older/hand-edited files may omit the mesh; regenerate it from the parameters.
            if (obj.MeshBlueprint == null)
                obj.MeshBlueprint = parametric.BuildMesh();
        }

        var vm = new SceneObjectViewModel(obj);
        foreach (var child in data.Children ?? new List<ProjectObjectData>())
            vm.AddChildViewModel(FromData(child));
        return vm;
    }

    private static ProjectMeshData ToData(MeshData mesh)
    {
        var vertices = mesh.Vertices;
        var data = new ProjectMeshData
        {
            Positions = new float[vertices.Length * 3],
            Normals = new float[vertices.Length * 3],
            Tangents = new float[vertices.Length * 3],
            Bitangents = new float[vertices.Length * 3],
            Colors = new float[vertices.Length * 4],
            TexCoords = new float[vertices.Length * 2],
            Indices = (uint[])mesh.Indices.Clone()
        };

        for (int i = 0; i < vertices.Length; i++)
        {
            var v = vertices[i];
            int p = i * 3;
            data.Positions[p] = v.Position.X;
            data.Positions[p + 1] = v.Position.Y;
            data.Positions[p + 2] = v.Position.Z;
            data.Normals[p] = v.Normal.X;
            data.Normals[p + 1] = v.Normal.Y;
            data.Normals[p + 2] = v.Normal.Z;
            data.Tangents[p] = v.Tangent.X;
            data.Tangents[p + 1] = v.Tangent.Y;
            data.Tangents[p + 2] = v.Tangent.Z;
            data.Bitangents[p] = v.Bitangent.X;
            data.Bitangents[p + 1] = v.Bitangent.Y;
            data.Bitangents[p + 2] = v.Bitangent.Z;

            int c = i * 4;
            data.Colors[c] = v.Color.X;
            data.Colors[c + 1] = v.Color.Y;
            data.Colors[c + 2] = v.Color.Z;
            data.Colors[c + 3] = v.Color.W;

            int t = i * 2;
            data.TexCoords[t] = v.TexCoord.X;
            data.TexCoords[t + 1] = v.TexCoord.Y;
        }

        return data;
    }

    private static MeshData? FromData(ProjectMeshData? data)
    {
        if (data == null || data.Positions == null || data.Positions.Length < 3
            || data.Indices == null || data.Indices.Length == 0)
            return null;

        var positions = data.Positions;
        var normals = data.Normals ?? Array.Empty<float>();
        var tangents = data.Tangents ?? Array.Empty<float>();
        var bitangents = data.Bitangents ?? Array.Empty<float>();
        var colors = data.Colors ?? Array.Empty<float>();
        var texCoords = data.TexCoords ?? Array.Empty<float>();

        int count = positions.Length / 3;
        var vertices = new Vertex[count];
        for (int i = 0; i < count; i++)
        {
            int p = i * 3;
            int c = i * 4;
            int t = i * 2;
            vertices[i] = new Vertex(
                new Vector3D<float>(Get(positions, p), Get(positions, p + 1), Get(positions, p + 2)),
                new Vector3D<float>(Get(normals, p), Get(normals, p + 1), Get(normals, p + 2)),
                new Vector3D<float>(Get(tangents, p), Get(tangents, p + 1), Get(tangents, p + 2)),
                new Vector3D<float>(Get(bitangents, p), Get(bitangents, p + 1), Get(bitangents, p + 2)),
                new Vector4D<float>(Get(colors, c), Get(colors, c + 1), Get(colors, c + 2), Get(colors, c + 3, 1f)),
                new Vector2D<float>(Get(texCoords, t), Get(texCoords, t + 1)));
        }

        MeshFactory.EnsureTangents(vertices);
        if (data.Indices.Any(index => index >= vertices.Length))
            throw new InvalidDataException("Project mesh contains an index outside its vertex array.");
        return new MeshData(vertices, data.Indices);
    }

    private static ProjectMaterialData ToData(Material material) => new()
    {
        Name = material.Name,
        Albedo = new[] { material.Albedo.X, material.Albedo.Y, material.Albedo.Z, material.Albedo.W },
        Metallic = material.Metallic,
        Roughness = material.Roughness,
        Emissive = new[] { material.Emissive.X, material.Emissive.Y, material.Emissive.Z },
        EmissiveIntensity = material.EmissiveIntensity,
        Detail = (int)material.Detail,
        DetailScale = material.DetailScale,
        AlbedoMapPath = material.AlbedoMapPath,
        NormalMapPath = material.NormalMapPath
    };

    private static Material? FromData(ProjectMaterialData? data)
    {
        if (data == null)
            return null;

        return new Material
        {
            Name = data.Name,
            Albedo = new Vector4D<float>(
                Get(data.Albedo ?? Array.Empty<float>(), 0, 1f),
                Get(data.Albedo ?? Array.Empty<float>(), 1, 1f),
                Get(data.Albedo ?? Array.Empty<float>(), 2, 1f),
                Get(data.Albedo ?? Array.Empty<float>(), 3, 1f)),
            Metallic = data.Metallic,
            Roughness = data.Roughness,
            Emissive = new Vector3D<float>(
                Get(data.Emissive ?? Array.Empty<float>(), 0),
                Get(data.Emissive ?? Array.Empty<float>(), 1),
                Get(data.Emissive ?? Array.Empty<float>(), 2)),
            EmissiveIntensity = data.EmissiveIntensity,
            Detail = (SurfaceDetail)Math.Clamp(data.Detail, 0, (int)SurfaceDetail.WindowGlass),
            DetailScale = data.DetailScale > 0.001f ? data.DetailScale : 1f,
            AlbedoMapPath = data.AlbedoMapPath,
            NormalMapPath = data.NormalMapPath
        };
    }

    private static ProjectLightData? ToData(Light? light)
    {
        if (light == null)
            return null;

        var data = new ProjectLightData
        {
            Type = light switch
            {
                DirectionalLight => "Directional",
                PointLight => "Point",
                SpotLight => "Spot",
                _ => "Directional"
            },
            Name = light.Name,
            Enabled = light.Enabled,
            Color = new[] { light.Color.X, light.Color.Y, light.Color.Z },
            Intensity = light.Intensity
        };

        switch (light)
        {
            case DirectionalLight directional:
                data.Direction = new[] { directional.Direction.X, directional.Direction.Y, directional.Direction.Z };
                data.CastShadows = directional.CastShadows;
                data.ShadowStrength = directional.ShadowStrength;
                break;
            case PointLight point:
                data.Position = new[] { point.Position.X, point.Position.Y, point.Position.Z };
                data.Constant = point.Constant;
                data.Linear = point.Linear;
                data.Quadratic = point.Quadratic;
                data.Distance = point.Distance;
                data.CastShadows = point.CastShadows;
                break;
            case SpotLight spot:
                data.Position = new[] { spot.Position.X, spot.Position.Y, spot.Position.Z };
                data.Direction = new[] { spot.Direction.X, spot.Direction.Y, spot.Direction.Z };
                data.Constant = spot.Constant;
                data.Linear = spot.Linear;
                data.Quadratic = spot.Quadratic;
                data.CutOff = spot.CutOff;
                data.OuterCutOff = spot.OuterCutOff;
                data.CastShadows = spot.CastShadows;
                break;
        }

        return data;
    }

    private static Light? FromData(ProjectLightData? data)
    {
        if (data == null)
            return null;

        Light light = data.Type switch
        {
            "Point" => new PointLight(),
            "Spot" => new SpotLight(),
            _ => new DirectionalLight()
        };

        light.Name = data.Name;
        light.Enabled = data.Enabled;
        light.Color = ToVector3(data.Color, Vector3D<float>.One);
        light.Intensity = data.Intensity;

        switch (light)
        {
            case DirectionalLight directional:
                directional.Direction = ToVector3(data.Direction, -Vector3D<float>.UnitY);
                directional.CastShadows = data.CastShadows;
                directional.ShadowStrength = data.ShadowStrength;
                break;
            case PointLight point:
                point.Position = ToVector3(data.Position, Vector3D<float>.Zero);
                point.Constant = data.Constant;
                point.Linear = data.Linear;
                point.Quadratic = data.Quadratic;
                point.Distance = data.Distance;
                point.CastShadows = data.CastShadows;
                break;
            case SpotLight spot:
                spot.Position = ToVector3(data.Position, Vector3D<float>.Zero);
                spot.Direction = ToVector3(data.Direction, -Vector3D<float>.UnitZ);
                spot.Constant = data.Constant;
                spot.Linear = data.Linear;
                spot.Quadratic = data.Quadratic;
                spot.CutOff = data.CutOff;
                spot.OuterCutOff = data.OuterCutOff;
                spot.CastShadows = data.CastShadows;
                break;
        }

        return light;
    }

    private static float Get(float[] values, int index, float fallback = 0f)
        => index >= 0 && index < values.Length ? values[index] : fallback;

    private static Vector3D<float> ToVector3(float[]? values, Vector3D<float> fallback)
        => values != null && values.Length >= 3
            ? new Vector3D<float>(values[0], values[1], values[2])
            : fallback;

    private static Quaternion<float> ToQuaternion(float[]? values)
        => values != null && values.Length >= 4
            ? new Quaternion<float>(values[0], values[1], values[2], values[3])
            : Quaternion<float>.Identity;
}
