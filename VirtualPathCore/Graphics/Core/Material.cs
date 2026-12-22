using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.OpenGL;

namespace VirtualPathCore.Graphics.Core;

public class Material : IDisposable
{
    private bool _disposed;

    public string Name { get; set; } = "Default";

    public Vector4D<float> Albedo { get; set; } = new(1.0f, 1.0f, 1.0f, 1.0f);

    public float Metallic { get; set; } = 0.0f;

    public float Roughness { get; set; } = 1.0f;

    public Vector3D<float> Emissive { get; set; } = Vector3D<float>.Zero;

    public float EmissiveIntensity { get; set; } = 0.0f;

    /// <summary>Procedural micro-surface style evaluated in the PBR fragment shader.</summary>
    public SurfaceDetail Detail { get; set; } = SurfaceDetail.None;

    /// <summary>World-space tiling multiplier for <see cref="Detail"/> (1 = metres).</summary>
    public float DetailScale { get; set; } = 1.0f;

    public bool Wireframe { get; set; } = false;

    public bool CullFace { get; set; } = true;

    public bool DepthTest { get; set; } = true;

    public bool DepthWrite { get; set; } = true;

    public BlendMode BlendMode { get; set; } = BlendMode.Opaque;

    public Texture? AlbedoMap { get; set; }

    public Texture? NormalMap { get; set; }

    public Texture? MetallicRoughnessMap { get; set; }

    public Texture? EmissiveMap { get; set; }

    /// <summary>Path of the albedo texture. The renderer owns decoding and GPU lifetime.</summary>
    public string? AlbedoMapPath { get; set; }

    /// <summary>Path of the normal texture. The renderer owns decoding and GPU lifetime.</summary>
    public string? NormalMapPath { get; set; }

    private readonly Dictionary<string, object> _customProperties = new();

    public T? GetCustomProperty<T>(string name)
    {
        if (_customProperties.TryGetValue(name, out var value) && value is T result)
        {
            return result;
        }
        return default;
    }

    public void SetCustomProperty<T>(string name, T value)
    {
        _customProperties[name] = value!;
    }

    public Material Clone()
    {
        return new Material
        {
            Name = Name + "_clone",
            Albedo = Albedo,
            Metallic = Metallic,
            Roughness = Roughness,
            Emissive = Emissive,
            EmissiveIntensity = EmissiveIntensity,
            Detail = Detail,
            DetailScale = DetailScale,
            Wireframe = Wireframe,
            CullFace = CullFace,
            DepthTest = DepthTest,
            DepthWrite = DepthWrite,
            BlendMode = BlendMode,
            AlbedoMap = AlbedoMap,
            NormalMap = NormalMap,
            MetallicRoughnessMap = MetallicRoughnessMap,
            EmissiveMap = EmissiveMap,
            AlbedoMapPath = AlbedoMapPath,
            NormalMapPath = NormalMapPath
        };
    }

    public void Apply(RenderPipeline pipeline)
    {
        pipeline.SetUniform("Albedo", Albedo);
        pipeline.SetUniform("Metallic", Metallic);
        pipeline.SetUniform("Roughness", Roughness);

        if (AlbedoMap != null)
        {
            pipeline.SetUniform("HasAlbedoMap", 1);
            pipeline.SetUniform("AlbedoMap", 0, AlbedoMap);
        }
        else
        {
            pipeline.SetUniform("HasAlbedoMap", 0);
        }

        if (NormalMap != null)
        {
            pipeline.SetUniform("HasNormalMap", 1);
            pipeline.SetUniform("NormalMap", 1, NormalMap);
        }
        else
        {
            pipeline.SetUniform("HasNormalMap", 0);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;

        AlbedoMap?.Dispose();
        NormalMap?.Dispose();
        MetallicRoughnessMap?.Dispose();
        EmissiveMap?.Dispose();

        _disposed = true;
        GC.SuppressFinalize(this);
    }
}

public enum BlendMode
{
    Opaque,
    Masked,
    Transparent,
    Additive
}

/// <summary>
/// Procedural surface detail kinds evaluated in world space by the PBR shader.
/// Kept numeric so project files and batch keys stay serialization-friendly.
/// </summary>
public enum SurfaceDetail
{
    None = 0,
    BrushedMetal = 1,
    PaintedMetal = 2,
    Concrete = 3,
    Cardboard = 4,
    Wood = 5,
    Rubber = 6,
    Screen = 7,
    EpoxyFloor = 8,
    WindowGlass = 9
}