using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;

namespace VirtualPathCore.Services;

/// <summary>Material parameters a mesh batch is grouped by (PBR + procedural detail + emissive).</summary>
public readonly record struct BatchMaterial(
    Vector4D<float> Albedo, float Metallic, float Roughness,
    Vector3D<float> Emissive, float EmissiveIntensity, SurfaceDetail Detail, float DetailScale);

/// <summary>World-space merged geometry for all batchable objects sharing one material.</summary>
public sealed class MeshBatch
{
    public BatchMaterial Material { get; init; }
    public Vertex[] Vertices { get; init; } = Array.Empty<Vertex>();
    public uint[] Indices { get; init; } = Array.Empty<uint>();
    public int SourceObjects { get; init; }
}

/// <summary>Result of <see cref="MeshBatcher.BuildPlan"/>.</summary>
public sealed class MeshBatchPlan
{
    public List<MeshBatch> Batches { get; } = new();
    public List<SceneObject> Unbatched { get; } = new();
    public int BatchedObjects { get; set; }
}

/// <summary>
/// Groups active, untextured objects that share a material into merged world-space
/// meshes so they can be drawn with one draw call per material. Pure CPU helper so
/// the merge logic is unit-testable without a graphics context.
/// </summary>
public static class MeshBatcher
{
    public static MeshBatchPlan BuildPlan(IEnumerable<SceneObject> objects, Func<SceneObject, bool>? exclude = null)
    {
        var plan = new MeshBatchPlan();
        var builders = new Dictionary<BatchMaterial, Builder>();
        var order = new List<BatchMaterial>();

        foreach (var obj in objects)
        {
            if (obj == null || !obj.Active)
                continue;

            bool hasGeometry = obj.MeshBlueprint is { } blueprint && blueprint.Vertices.Length > 0 && blueprint.Indices.Length > 0;
            if (!hasGeometry)
                continue;

            var material = obj.Material;
            bool batchable = material != null
                             && string.IsNullOrWhiteSpace(material.AlbedoMapPath)
                             && string.IsNullOrWhiteSpace(material.NormalMapPath)
                             && (exclude == null || !exclude(obj));

            if (!batchable)
            {
                plan.Unbatched.Add(obj);
                continue;
            }

            var key = new BatchMaterial(material!.Albedo, material.Metallic, material.Roughness,
                material.Emissive, material.EmissiveIntensity, material.Detail, material.DetailScale);
            if (!builders.TryGetValue(key, out var builder))
            {
                builder = new Builder();
                builders[key] = builder;
                order.Add(key);
            }

            builder.Append(obj);
            plan.BatchedObjects++;
        }

        foreach (var key in order)
        {
            var builder = builders[key];
            plan.Batches.Add(new MeshBatch
            {
                Material = key,
                Vertices = builder.Vertices.ToArray(),
                Indices = builder.Indices.ToArray(),
                SourceObjects = builder.SourceObjects
            });
        }

        return plan;
    }

    private sealed class Builder
    {
        public readonly List<Vertex> Vertices = new();
        public readonly List<uint> Indices = new();
        public int SourceObjects;

        public void Append(SceneObject obj)
        {
            var blueprint = obj.MeshBlueprint!;
            var world = obj.Transform.WorldMatrix;
            bool hasScale = world.M11 != 1f || world.M12 != 0f || world.M13 != 0f ||
                            world.M21 != 0f || world.M22 != 1f || world.M23 != 0f ||
                            world.M31 != 0f || world.M32 != 0f || world.M33 != 1f ||
                            world.M41 != 0f || world.M42 != 0f || world.M43 != 0f;
            Matrix4X4<float> normalMatrix = default;
            if (hasScale)
                normalMatrix = Matrix4X4.Transpose(world.Invert());

            uint baseVertex = (uint)Vertices.Count;
            foreach (var v in blueprint.Vertices)
            {
                if (!hasScale)
                {
                    Vertices.Add(v);
                    continue;
                }

                var position = Vector3D.Transform(v.Position, world);
                var normal = Normalize(TransformNormal(v.Normal, normalMatrix));
                var tangent = Normalize(TransformNormal(v.Tangent, world));
                var bitangent = Normalize(TransformNormal(v.Bitangent, world));
                Vertices.Add(new Vertex(position, normal, tangent, bitangent, v.Color, v.TexCoord));
            }

            foreach (var index in blueprint.Indices)
                Indices.Add(baseVertex + index);
            SourceObjects++;
        }

        private static Vector3D<float> TransformNormal(Vector3D<float> v, Matrix4X4<float> m)
        {
            if (v.X == 0f && v.Y == 0f && v.Z == 0f)
                return v;
            return Vector3D.TransformNormal(v, m);
        }

        private static Vector3D<float> Normalize(Vector3D<float> v)
        {
            float len = MathF.Sqrt(v.X * v.X + v.Y * v.Y + v.Z * v.Z);
            return len > 1e-6f ? v * (1f / len) : v;
        }
    }
}
