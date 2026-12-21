using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Exports the scene as glTF 2.0. CPU-side MeshBlueprint data is retained by the
/// renderer, so exporting works after the object has already been drawn.
/// </summary>
public class ModelExporterService
{
    /// <summary>Export world-space meshes as a binary STL file (coordinates in millimetres).</summary>
    public void ExportStl(string filePath, IReadOnlyList<SceneObjectViewModel> objects)
        => MeshFileService.ExportStl(filePath, objects);

    /// <summary>Export world-space meshes as an OBJ file with an MTL material sidecar (millimetres).</summary>
    public void ExportObj(string filePath, IReadOnlyList<SceneObjectViewModel> objects)
        => MeshFileService.ExportObj(filePath, objects);

    public void ExportScene(string filePath, IReadOnlyList<SceneObjectViewModel> objects)
    {
        var context = new ExportContext();

        var rootNodes = new List<int>();
        foreach (var vm in objects)
            rootNodes.Add(context.AddNode(vm));

        if (context.Meshes.Count == 0)
            throw new InvalidDataException("The scene contains no meshes to export.");

        var gltf = new Dictionary<string, object>
        {
            ["asset"] = new Dictionary<string, object> { ["version"] = "2.0", ["generator"] = "VirtualPathCore" },
            ["scene"] = 0,
            ["scenes"] = new List<Dictionary<string, object>>
            {
                new() { ["nodes"] = rootNodes }
            },
            ["nodes"] = context.Nodes,
            ["meshes"] = context.Meshes,
            ["accessors"] = context.Accessors,
            ["bufferViews"] = context.BufferViews,
            ["materials"] = context.Materials,
            ["buffers"] = new List<Dictionary<string, object>>
            {
                new()
                {
                    ["byteLength"] = context.Buffer.Count,
                    ["uri"] = "data:application/octet-stream;base64," + Convert.ToBase64String(context.Buffer.ToArray())
                }
            }
        };

        if (context.Images.Count > 0)
        {
            gltf["images"] = context.Images;
            gltf["textures"] = context.Textures;
        }

        var json = JsonSerializer.Serialize(gltf, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(filePath, json);
    }

    private sealed class ExportContext
    {
        public List<Dictionary<string, object>> Nodes { get; } = new();
        public List<Dictionary<string, object>> Meshes { get; } = new();
        public List<Dictionary<string, object>> Accessors { get; } = new();
        public List<Dictionary<string, object>> BufferViews { get; } = new();
        public List<Dictionary<string, object>> Materials { get; } = new();
        public List<Dictionary<string, object>> Images { get; } = new();
        public List<Dictionary<string, object>> Textures { get; } = new();
        public List<byte> Buffer { get; } = new();

        private readonly Dictionary<string, int> _textureIndexByPath = new(StringComparer.OrdinalIgnoreCase);

        public int AddNode(SceneObjectViewModel vm)
        {
            var node = new Dictionary<string, object>
            {
                ["name"] = vm.Name,
                ["translation"] = new[] { vm.PositionX, vm.PositionY, vm.PositionZ },
                ["rotation"] = new[]
                {
                    vm.SceneObject.Transform.Rotation.X,
                    vm.SceneObject.Transform.Rotation.Y,
                    vm.SceneObject.Transform.Rotation.Z,
                    vm.SceneObject.Transform.Rotation.W
                },
                ["scale"] = new[] { vm.ScaleX, vm.ScaleY, vm.ScaleZ }
            };

            int nodeIndex = Nodes.Count;
            Nodes.Add(node);

            var mesh = vm.SceneObject.MeshBlueprint;
            if (mesh != null)
                node["mesh"] = AddMesh(vm, mesh);

            if (vm.Children.Count > 0)
            {
                var children = new List<int>();
                foreach (var child in vm.Children)
                    children.Add(AddNode(child));
                node["children"] = children;
            }

            return nodeIndex;
        }

        private int AddMesh(SceneObjectViewModel vm, MeshData mesh)
        {
            var vertices = mesh.Vertices;
            var positions = new float[vertices.Length * 3];
            var normals = new float[vertices.Length * 3];
            var texCoords = new float[vertices.Length * 2];

            for (int i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                int p = i * 3;
                positions[p] = v.Position.X;
                positions[p + 1] = v.Position.Y;
                positions[p + 2] = v.Position.Z;
                normals[p] = v.Normal.X;
                normals[p + 1] = v.Normal.Y;
                normals[p + 2] = v.Normal.Z;

                int t = i * 2;
                texCoords[t] = v.TexCoord.X;
                texCoords[t + 1] = v.TexCoord.Y;
            }

            int positionAccessor = AddAccessorFloats(positions, "VEC3", 34962, withBounds: true);
            int normalAccessor = AddAccessorFloats(normals, "VEC3", 34962, withBounds: false);
            int texCoordAccessor = AddAccessorFloats(texCoords, "VEC2", 34962, withBounds: false);
            int indexAccessor = AddAccessorIndices(mesh.Indices);

            var primitive = new Dictionary<string, object>
            {
                ["attributes"] = new Dictionary<string, int>
                {
                    ["POSITION"] = positionAccessor,
                    ["NORMAL"] = normalAccessor,
                    ["TEXCOORD_0"] = texCoordAccessor
                },
                ["indices"] = indexAccessor,
                ["mode"] = 4
            };

            int materialIndex = AddMaterial(vm.SceneObject.Material);
            if (materialIndex >= 0)
                primitive["material"] = materialIndex;

            var gltfMesh = new Dictionary<string, object>
            {
                ["name"] = vm.Name,
                ["primitives"] = new List<Dictionary<string, object>> { primitive }
            };

            int meshIndex = Meshes.Count;
            Meshes.Add(gltfMesh);
            return meshIndex;
        }

        private int AddAccessorFloats(float[] values, string type, int target, bool withBounds)
        {
            var bytes = MemoryMarshal.AsBytes(values.AsSpan()).ToArray();
            int offset = Append(bytes);
            int viewIndex = BufferViews.Count;
            BufferViews.Add(new Dictionary<string, object>
            {
                ["buffer"] = 0,
                ["byteOffset"] = offset,
                ["byteLength"] = bytes.Length,
                ["target"] = target
            });

            int components = type switch { "VEC3" => 3, "VEC2" => 2, _ => 1 };
            var accessor = new Dictionary<string, object>
            {
                ["bufferView"] = viewIndex,
                ["componentType"] = 5126,
                ["count"] = values.Length / components,
                ["type"] = type
            };

            if (withBounds)
            {
                var (min, max) = MinMax(values, components);
                accessor["min"] = min;
                accessor["max"] = max;
            }

            int index = Accessors.Count;
            Accessors.Add(accessor);
            return index;
        }

        private int AddAccessorIndices(uint[] indices)
        {
            var bytes = MemoryMarshal.AsBytes(indices.AsSpan()).ToArray();
            int offset = Append(bytes);
            int viewIndex = BufferViews.Count;
            BufferViews.Add(new Dictionary<string, object>
            {
                ["buffer"] = 0,
                ["byteOffset"] = offset,
                ["byteLength"] = bytes.Length,
                ["target"] = 34963
            });

            int index = Accessors.Count;
            Accessors.Add(new Dictionary<string, object>
            {
                ["bufferView"] = viewIndex,
                ["componentType"] = 5125,
                ["count"] = indices.Length,
                ["type"] = "SCALAR"
            });
            return index;
        }

        private int AddMaterial(Material? material)
        {
            if (material == null)
                return -1;

            var pbr = new Dictionary<string, object>
            {
                ["baseColorFactor"] = new[] { material.Albedo.X, material.Albedo.Y, material.Albedo.Z, material.Albedo.W },
                ["metallicFactor"] = material.Metallic,
                ["roughnessFactor"] = material.Roughness
            };

            int albedoTexture = AddTexture(material.AlbedoMapPath);
            if (albedoTexture >= 0)
                pbr["baseColorTexture"] = new Dictionary<string, object> { ["index"] = albedoTexture };

            var data = new Dictionary<string, object>
            {
                ["name"] = material.Name,
                ["pbrMetallicRoughness"] = pbr
            };

            int normalTexture = AddTexture(material.NormalMapPath);
            if (normalTexture >= 0)
                data["normalTexture"] = new Dictionary<string, object> { ["index"] = normalTexture };

            int materialIndex = Materials.Count;
            Materials.Add(data);
            return materialIndex;
        }

        private int AddTexture(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                return -1;

            if (_textureIndexByPath.TryGetValue(path, out int existing))
                return existing;

            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                string mime = Path.GetExtension(path).ToLowerInvariant() switch
                {
                    ".jpg" or ".jpeg" => "image/jpeg",
                    ".webp" => "image/webp",
                    _ => "image/png"
                };

                int imageIndex = Images.Count;
                Images.Add(new Dictionary<string, object>
                {
                    ["uri"] = $"data:{mime};base64,{Convert.ToBase64String(bytes)}"
                });

                int textureIndex = Textures.Count;
                Textures.Add(new Dictionary<string, object> { ["source"] = imageIndex });
                _textureIndexByPath[path] = textureIndex;
                return textureIndex;
            }
            catch
            {
                return -1;
            }
        }

        private int Append(byte[] bytes)
        {
            while (Buffer.Count % 4 != 0)
                Buffer.Add(0);

            int offset = Buffer.Count;
            Buffer.AddRange(bytes);
            return offset;
        }

        private static (float[] min, float[] max) MinMax(float[] values, int components)
        {
            var min = Enumerable.Repeat(float.MaxValue, components).ToArray();
            var max = Enumerable.Repeat(float.MinValue, components).ToArray();
            for (int i = 0; i < values.Length; i += components)
            {
                for (int c = 0; c < components; c++)
                {
                    float value = values[i + c];
                    if (value < min[c]) min[c] = value;
                    if (value > max[c]) max[c] = value;
                }
            }
            return (min, max);
        }
    }
}
