using System;
using System.Text.Json.Serialization;
using Silk.NET.Maths;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Models;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ParametricKind
{
    Box,
    Cylinder,
    Tube,
    Prism
}

/// <summary>
/// Parameters of a CAD-style parametric primitive. Editing a parameter regenerates
/// the mesh from these values instead of scaling the transform, so dimensions stay
/// exact (displayed in the active length unit) and bevels keep their true size.
/// All lengths are stored in metres, matching the scene convention.
/// </summary>
public sealed class ParametricPrimitive
{
    public const float MinSize = 0.001f;
    public const float MaxSize = 1000f;
    public const int MinRadialSides = 8;
    public const int MaxRadialSides = 128;
    public const int MinPrismSides = 3;
    public const int MaxPrismSides = 64;

    public ParametricKind Kind { get; set; } = ParametricKind.Box;

    /// <summary>Box size along X (length).</summary>
    public float SizeX { get; set; } = 0.4f;

    /// <summary>Box size along Y (height).</summary>
    public float SizeY { get; set; } = 0.4f;

    /// <summary>Box size along Z (depth).</summary>
    public float SizeZ { get; set; } = 0.4f;

    /// <summary>Edge bevel for boxes and cylinders.</summary>
    public float Bevel { get; set; } = 0.01f;

    /// <summary>Cylinder radius / tube outer radius / prism circumradius.</summary>
    public float Radius { get; set; } = 0.15f;

    /// <summary>Tube inner radius (bore).</summary>
    public float InnerRadius { get; set; } = 0.1f;

    /// <summary>Height along Y for cylinders, tubes and prisms.</summary>
    public float Height { get; set; } = 0.4f;

    /// <summary>Radial segments for cylinders/tubes, or side count for prisms.</summary>
    public int Sides { get; set; } = 24;

    public static ParametricPrimitive CreateBox(float x = 0.4f, float y = 0.4f, float z = 0.4f, float bevel = 0.01f)
        => new() { Kind = ParametricKind.Box, SizeX = x, SizeY = y, SizeZ = z, Bevel = bevel };

    public static ParametricPrimitive CreateCylinder(float radius = 0.15f, float height = 0.4f, float bevel = 0.01f, int sides = 24)
        => new() { Kind = ParametricKind.Cylinder, Radius = radius, Height = height, Bevel = bevel, Sides = sides };

    public static ParametricPrimitive CreateTube(float outerRadius = 0.15f, float innerRadius = 0.1f, float height = 0.3f, int sides = 24)
        => new() { Kind = ParametricKind.Tube, Radius = outerRadius, InnerRadius = innerRadius, Height = height, Sides = sides };

    public static ParametricPrimitive CreatePrism(int sides = 6, float circumRadius = 0.15f, float height = 0.3f)
        => new() { Kind = ParametricKind.Prism, Sides = sides, Radius = circumRadius, Height = height };

    public ParametricPrimitive Clone() => (ParametricPrimitive)MemberwiseClone();

    /// <summary>Clamp all parameters into valid ranges (keeps inner radius below the outer radius).</summary>
    public ParametricPrimitive Clamp()
    {
        SizeX = Math.Clamp(SizeX, MinSize, MaxSize);
        SizeY = Math.Clamp(SizeY, MinSize, MaxSize);
        SizeZ = Math.Clamp(SizeZ, MinSize, MaxSize);
        Radius = Math.Clamp(Radius, MinSize, MaxSize * 0.5f);
        Height = Math.Clamp(Height, MinSize, MaxSize);
        InnerRadius = Math.Clamp(InnerRadius, MinSize * 0.5f, Radius * 0.95f);
        Bevel = Math.Clamp(Bevel, 0f, MathF.Min(SizeX, MathF.Min(SizeY, SizeZ)) * 0.45f);
        switch (Kind)
        {
            case ParametricKind.Cylinder:
            case ParametricKind.Tube:
                Bevel = Math.Clamp(Bevel, 0f, MathF.Min(Radius * 0.45f, Height * 0.45f));
                Sides = Math.Clamp(Sides, MinRadialSides, MaxRadialSides);
                break;
            case ParametricKind.Prism:
                Bevel = 0f;
                Sides = Math.Clamp(Sides, MinPrismSides, MaxPrismSides);
                break;
            default:
                Sides = Math.Clamp(Sides, MinRadialSides, MaxRadialSides);
                break;
        }
        return this;
    }

    /// <summary>Regenerate the mesh for these parameters (centred on the local origin).</summary>
    public MeshData BuildMesh()
    {
        var p = Clone().Clamp();
        var builder = new MeshBuilder();
        switch (p.Kind)
        {
            case ParametricKind.Cylinder:
                builder.AddCylinder(Vector3D<float>.Zero, p.Radius, p.Height, p.Sides, p.Bevel);
                break;
            case ParametricKind.Tube:
                builder.AddTube(Vector3D<float>.Zero, p.Radius, p.InnerRadius, p.Height, p.Sides);
                break;
            case ParametricKind.Prism:
                builder.AddPrismY(Vector3D<float>.Zero, p.Sides, p.Radius, p.Height);
                break;
            default:
                builder.AddBox(Vector3D<float>.Zero, new Vector3D<float>(p.SizeX, p.SizeY, p.SizeZ), p.Bevel);
                break;
        }
        return builder.Build();
    }
}
