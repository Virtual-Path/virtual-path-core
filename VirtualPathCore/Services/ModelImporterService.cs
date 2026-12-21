using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.ViewModels;

namespace VirtualPathCore.Services;

/// <summary>
/// Minimal glTF 2.0 / GLB importer. Supports the common vertex attributes,
/// indexed primitives, node hierarchy, TRS transforms and PBR material factors.
/// </summary>
public class ModelImporterService
{
    public List<SceneObjectViewModel> ImportModel(string filePath, SceneService sceneService)
    {
        _ = sceneService;
        string ext = Path.GetExtension(filePath).ToLowerInvariant();
        if (ext is ".stl" or ".obj")
            return MeshFileService.Import(filePath);
        if (ext is not (".glb" or ".gltf"))
            throw new NotSupportedException($"Unsupported model format: {ext}");

        var context = GltfContext.Load(filePath);
        var result = context.BuildScene();
        if (result.Count == 0)
            throw new InvalidDataException("The model contains no meshes or nodes.");

        return result;
    }

    private sealed class GltfContext
    {
        private readonly JsonElement _root;
        private readonly string _baseDirectory;
        private readonly byte[][] _buffers;
        private readonly List<string?> _texturePaths;
        private readonly List<ProjectMaterialData> _materials;
        private readonly AccessorReader _accessors;

        private GltfContext(JsonElement root, string baseDirectory, byte[][] buffers,
            List<string?> texturePaths, List<ProjectMaterialData> materials)
        {
            _root = root;
            _baseDirectory = baseDirectory;
            _buffers = buffers;
            _texturePaths = texturePaths;
            _materials = materials;
            _accessors = new AccessorReader(root, buffers);
        }

        public static GltfContext Load(string filePath)
        {
            string baseDirectory = Path.GetDirectoryName(filePath) ?? ".";
            string extension = Path.GetExtension(filePath).ToLowerInvariant();

            string json;
            byte[]? glbBin = null;
            if (extension == ".glb")
                (json, glbBin) = ReadGlb(filePath);
            else
                json = File.ReadAllText(filePath);

            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });

            var root = document.RootElement.Clone();
            var buffers = ReadBuffers(root, baseDirectory, glbBin);
            var (texturePaths, materials) = ReadMaterials(root, baseDirectory, buffers);
            return new GltfContext(root, baseDirectory, buffers, texturePaths, materials);
        }

        public List<SceneObjectViewModel> BuildScene()
        {
            var nodes = GetArray(_root, "nodes");
            var meshes = GetArray(_root, "meshes");

            if (nodes.Count == 0)
                return BuildMeshesWithoutNodes(meshes);

            var childIndices = new HashSet<int>();
            foreach (var node in nodes)
            {
                if (node.TryGetProperty("children", out var children))
                {
                    foreach (var child in children.EnumerateArray())
                        childIndices.Add(child.GetInt32());
                }
            }

            var built = new Dictionary<int, SceneObjectViewModel>();
            var visiting = new HashSet<int>();

            SceneObjectViewModel BuildNode(int index)
            {
                if (built.TryGetValue(index, out var existing))
                    return existing;
                if (!visiting.Add(index))
                    throw new InvalidDataException($"Node hierarchy contains a cycle at node {index}.");
                if (index < 0 || index >= nodes.Count)
                    throw new InvalidDataException($"Node index out of range: {index}");

                var node = nodes[index];
                string name = node.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString() ?? $"Node {index}"
                    : $"Node {index}";

                var obj = new SceneObject { Name = name };
                ApplyNodeTransform(obj, node);

                var vm = new SceneObjectViewModel(obj);
                built[index] = vm;

                if (node.TryGetProperty("children", out var children))
                {
                    foreach (var child in children.EnumerateArray())
                        vm.AddChildViewModel(BuildNode(child.GetInt32()));
                }

                if (node.TryGetProperty("mesh", out var meshElement))
                {
                    int meshIndex = meshElement.GetInt32();
                    var primitives = BuildMeshPrimitives(meshIndex, name, meshes);
                    if (primitives.Count == 1)
                    {
                        obj.MeshBlueprint = primitives[0].SceneObject.MeshBlueprint;
                        obj.Material = primitives[0].SceneObject.Material;
                    }
                    else
                    {
                        foreach (var primitive in primitives)
                            vm.AddChildViewModel(primitive);
                    }
                }

                visiting.Remove(index);
                return vm;
            }

            var roots = new List<SceneObjectViewModel>();
            var sceneRoots = GetSceneRoots(_root);
            if (sceneRoots.Count > 0)
            {
                foreach (int index in sceneRoots)
                    roots.Add(BuildNode(index));
            }
            else
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    if (!childIndices.Contains(i))
                        roots.Add(BuildNode(i));
                }
            }

            return roots;
        }

        private List<SceneObjectViewModel> BuildMeshesWithoutNodes(List<JsonElement> meshes)
        {
            var result = new List<SceneObjectViewModel>();
            for (int i = 0; i < meshes.Count; i++)
                result.AddRange(BuildMeshPrimitives(i, $"Mesh {i}", meshes));
            return result;
        }

        private List<SceneObjectViewModel> BuildMeshPrimitives(int meshIndex, string fallbackName, IReadOnlyList<JsonElement> meshes)
        {
            var result = new List<SceneObjectViewModel>();
            if (meshIndex < 0 || meshIndex >= meshes.Count)
                return result;

            var mesh = meshes[meshIndex];
            string meshName = mesh.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString() ?? fallbackName
                : fallbackName;

            if (!mesh.TryGetProperty("primitives", out var primitives))
                return result;

            int primitiveIndex = 0;
            foreach (var primitive in primitives.EnumerateArray())
            {
                var built = BuildPrimitive(primitive, meshName, primitiveIndex, primitives.GetArrayLength());
                if (built != null)
                    result.Add(built);
                primitiveIndex++;
            }

            return result;
        }

        private SceneObjectViewModel? BuildPrimitive(JsonElement primitive, string meshName, int primitiveIndex, int primitiveCount)
        {
            if (!primitive.TryGetProperty("attributes", out var attributes)
                || !attributes.TryGetProperty("POSITION", out var positionAccessor))
                return null;

            var positions = _accessors.ReadFloats(positionAccessor.GetInt32(), 3);
            if (positions.Length == 0)
                return null;

            int vertexCount = positions.Length / 3;
            var vertices = new Vertex[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                int p = i * 3;
                vertices[i] = new Vertex(new Vector3D<float>(positions[p], positions[p + 1], positions[p + 2]));
            }

            bool hasNormals = false;
            if (attributes.TryGetProperty("NORMAL", out var normalAccessor))
            {
                var normals = _accessors.ReadFloats(normalAccessor.GetInt32(), 3);
                if (normals.Length >= vertexCount * 3)
                {
                    hasNormals = true;
                    for (int i = 0; i < vertexCount; i++)
                    {
                        int p = i * 3;
                        var v = vertices[i];
                        v.Normal = new Vector3D<float>(normals[p], normals[p + 1], normals[p + 2]);
                        vertices[i] = v;
                    }

                    hasNormals = vertices.Any(v => v.Normal.X != 0 || v.Normal.Y != 0 || v.Normal.Z != 0);
                }
            }

            if (attributes.TryGetProperty("TEXCOORD_0", out var texCoordAccessor))
            {
                var texCoords = _accessors.ReadFloats(texCoordAccessor.GetInt32(), 2);
                if (texCoords.Length >= vertexCount * 2)
                {
                    for (int i = 0; i < vertexCount; i++)
                    {
                        int t = i * 2;
                        var v = vertices[i];
                        v.TexCoord = new Vector2D<float>(texCoords[t], texCoords[t + 1]);
                        vertices[i] = v;
                    }
                }
            }

            uint[] indices;
            if (primitive.TryGetProperty("indices", out var indexAccessor))
                indices = _accessors.ReadIndices(indexAccessor.GetInt32());
            else
                indices = Enumerable.Range(0, vertexCount).Select(i => (uint)i).ToArray();

            int mode = primitive.TryGetProperty("mode", out var modeElement) ? modeElement.GetInt32() : 4;
            indices = ConvertPrimitiveMode(indices, mode);

            if (indices.Any(index => index >= vertexCount))
                throw new InvalidDataException($"{meshName} has an index outside its vertex array.");

            if (!hasNormals)
                ComputeNormals(vertices, indices);

            MeshFactory.EnsureTangents(vertices);

            var material = ReadPrimitiveMaterial(primitive);
            string name = primitiveCount > 1 ? $"{meshName}_{primitiveIndex}" : meshName;

            var obj = new SceneObject
            {
                Name = name,
                MeshBlueprint = new MeshData(vertices, indices),
                Material = material ?? new Material
                {
                    Name = "Default",
                    Albedo = new Vector4D<float>(0.8f, 0.8f, 0.8f, 1f),
                    Metallic = 0f,
                    Roughness = 0.8f
                }
            };

            return new SceneObjectViewModel(obj);
        }

        private Material? ReadPrimitiveMaterial(JsonElement primitive)
        {
            if (!primitive.TryGetProperty("material", out var materialElement))
                return null;

            int index = materialElement.GetInt32();
            if (index < 0 || index >= _materials.Count)
                return null;

            var data = _materials[index];
            return new Material
            {
                Name = data.Name,
                Albedo = new Vector4D<float>(
                    Get(data.Albedo, 0, 1f), Get(data.Albedo, 1, 1f),
                    Get(data.Albedo, 2, 1f), Get(data.Albedo, 3, 1f)),
                Metallic = data.Metallic,
                Roughness = data.Roughness,
                AlbedoMapPath = data.AlbedoMapPath,
                NormalMapPath = data.NormalMapPath
            };
        }

        private static void ApplyNodeTransform(SceneObject obj, JsonElement node)
        {
            if (node.TryGetProperty("translation", out var translation))
            {
                obj.Transform.Position = new Vector3D<float>(
                    (float)translation[0].GetDouble(),
                    (float)translation[1].GetDouble(),
                    (float)translation[2].GetDouble());
            }

            if (node.TryGetProperty("rotation", out var rotation))
            {
                obj.Transform.Rotation = new Quaternion<float>(
                    (float)rotation[0].GetDouble(),
                    (float)rotation[1].GetDouble(),
                    (float)rotation[2].GetDouble(),
                    (float)rotation[3].GetDouble());
            }

            if (node.TryGetProperty("scale", out var scale))
            {
                obj.Transform.Scale = new Vector3D<float>(
                    (float)scale[0].GetDouble(),
                    (float)scale[1].GetDouble(),
                    (float)scale[2].GetDouble());
            }

            // Matrix-form nodes are still common in older exporters. glTF stores
            // them column-major; the translation lives in elements 12..14.
            if (node.TryGetProperty("matrix", out var matrix) && matrix.GetArrayLength() >= 16)
            {
                obj.Transform.Position = new Vector3D<float>(
                    (float)matrix[12].GetDouble(),
                    (float)matrix[13].GetDouble(),
                    (float)matrix[14].GetDouble());
            }
        }

        private static uint[] ConvertPrimitiveMode(uint[] indices, int mode)
        {
            if (mode == 4 || indices.Length < 3)
                return indices;

            var result = new List<uint>();
            if (mode == 5) // triangle strip
            {
                for (int i = 0; i + 2 < indices.Length; i++)
                {
                    if ((i & 1) == 0)
                    {
                        result.Add(indices[i]);
                        result.Add(indices[i + 1]);
                        result.Add(indices[i + 2]);
                    }
                    else
                    {
                        result.Add(indices[i + 1]);
                        result.Add(indices[i]);
                        result.Add(indices[i + 2]);
                    }
                }
            }
            else if (mode == 6) // triangle fan
            {
                for (int i = 1; i + 1 < indices.Length; i++)
                {
                    result.Add(indices[0]);
                    result.Add(indices[i]);
                    result.Add(indices[i + 1]);
                }
            }
            else
            {
                throw new NotSupportedException($"Unsupported glTF primitive mode: {mode}");
            }

            return result.ToArray();
        }

        private static void ComputeNormals(Vertex[] vertices, uint[] indices)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                v.Normal = Vector3D<float>.Zero;
                vertices[i] = v;
            }

            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                uint i0 = indices[i], i1 = indices[i + 1], i2 = indices[i + 2];
                if (i0 >= vertices.Length || i1 >= vertices.Length || i2 >= vertices.Length)
                    continue;

                var p0 = vertices[i0].Position;
                var p1 = vertices[i1].Position;
                var p2 = vertices[i2].Position;
                var normal = Vector3D.Cross(p1 - p0, p2 - p0);

                AddNormal(vertices, i0, normal);
                AddNormal(vertices, i1, normal);
                AddNormal(vertices, i2, normal);
            }

            for (int i = 0; i < vertices.Length; i++)
            {
                var v = vertices[i];
                float lengthSquared = v.Normal.X * v.Normal.X + v.Normal.Y * v.Normal.Y + v.Normal.Z * v.Normal.Z;
                v.Normal = lengthSquared > 1e-8f ? Vector3D.Normalize(v.Normal) : new Vector3D<float>(0, 1, 0);
                vertices[i] = v;
            }
        }

        private static void AddNormal(Vertex[] vertices, uint index, Vector3D<float> normal)
        {
            var v = vertices[index];
            v.Normal += normal;
            vertices[index] = v;
        }

        private static float Get(float[] values, int index, float fallback)
            => index >= 0 && index < values.Length ? values[index] : fallback;

        private static List<int> GetSceneRoots(JsonElement root)
        {
            var result = new List<int>();
            if (!root.TryGetProperty("scenes", out var scenes) || scenes.GetArrayLength() == 0)
                return result;

            int sceneIndex = root.TryGetProperty("scene", out var sceneElement) ? sceneElement.GetInt32() : 0;
            if (sceneIndex < 0 || sceneIndex >= scenes.GetArrayLength())
                sceneIndex = 0;

            if (scenes[sceneIndex].TryGetProperty("nodes", out var nodes))
            {
                foreach (var node in nodes.EnumerateArray())
                    result.Add(node.GetInt32());
            }
            return result;
        }

        private static List<JsonElement> GetArray(JsonElement root, string name)
        {
            var result = new List<JsonElement>();
            if (root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in value.EnumerateArray())
                    result.Add(item);
            }
            return result;
        }

        private static (List<string?> textures, List<ProjectMaterialData> materials)
            ReadMaterials(JsonElement root, string baseDirectory, byte[][] buffers)
        {
            var texturePaths = new List<string?>();
            if (root.TryGetProperty("textures", out var textures))
            {
                foreach (var texture in textures.EnumerateArray())
                {
                    int source = texture.TryGetProperty("source", out var sourceElement) ? sourceElement.GetInt32() : -1;
                    texturePaths.Add(source >= 0 ? GetImagePath(root, source, baseDirectory, buffers) : null);
                }
            }

            var materials = new List<ProjectMaterialData>();
            if (root.TryGetProperty("materials", out var materialsElement))
            {
                foreach (var material in materialsElement.EnumerateArray())
                {
                    var data = new ProjectMaterialData
                    {
                        Name = material.TryGetProperty("name", out var nameElement)
                            ? nameElement.GetString() ?? "Material"
                            : "Material"
                    };

                    if (material.TryGetProperty("pbrMetallicRoughness", out var pbr))
                    {
                        if (pbr.TryGetProperty("baseColorFactor", out var factor) && factor.GetArrayLength() >= 4)
                        {
                            data.Albedo = new[]
                            {
                                (float)factor[0].GetDouble(), (float)factor[1].GetDouble(),
                                (float)factor[2].GetDouble(), (float)factor[3].GetDouble()
                            };
                        }
                        data.Metallic = pbr.TryGetProperty("metallicFactor", out var metallic)
                            ? (float)metallic.GetDouble() : 1f;
                        data.Roughness = pbr.TryGetProperty("roughnessFactor", out var roughness)
                            ? (float)roughness.GetDouble() : 1f;
                        if (pbr.TryGetProperty("baseColorTexture", out var baseColorTexture)
                            && baseColorTexture.TryGetProperty("index", out var baseIndex))
                        {
                            data.AlbedoMapPath = GetTexturePath(texturePaths, baseIndex.GetInt32());
                        }
                    }

                    if (material.TryGetProperty("normalTexture", out var normalTexture)
                        && normalTexture.TryGetProperty("index", out var normalIndex))
                    {
                        data.NormalMapPath = GetTexturePath(texturePaths, normalIndex.GetInt32());
                    }

                    materials.Add(data);
                }
            }

            return (texturePaths, materials);
        }

        private static string? GetTexturePath(List<string?> paths, int index)
            => index >= 0 && index < paths.Count ? paths[index] : null;

        private static string? GetImagePath(JsonElement root, int imageIndex, string baseDirectory, byte[][] buffers)
        {
            if (!root.TryGetProperty("images", out var images) || imageIndex < 0 || imageIndex >= images.GetArrayLength())
                return null;

            var image = images[imageIndex];
            if (image.TryGetProperty("uri", out var uriElement))
            {
                string uri = uriElement.GetString() ?? "";
                if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] bytes = DecodeDataUri(uri);
                    return WriteTempImage(bytes, GetExtension(uri, ".png"));
                }

                string path = Path.Combine(baseDirectory, Uri.UnescapeDataString(uri));
                return File.Exists(path) ? path : null;
            }

            if (image.TryGetProperty("bufferView", out var viewIndex))
            {
                int index = viewIndex.GetInt32();
                if (!root.TryGetProperty("bufferViews", out var bufferViews)
                    || index < 0 || index >= bufferViews.GetArrayLength())
                    return null;

                var view = bufferViews[index];
                int bufferIndex = view.GetProperty("buffer").GetInt32();
                int offset = view.TryGetProperty("byteOffset", out var offsetElement) ? offsetElement.GetInt32() : 0;
                int length = view.GetProperty("byteLength").GetInt32();
                if (bufferIndex < 0 || bufferIndex >= buffers.Length)
                    return null;

                var source = buffers[bufferIndex];
                if (offset < 0 || length <= 0 || offset + length > source.Length)
                    return null;

                var data = new byte[length];
                Array.Copy(source, offset, data, 0, length);
                string extension = image.TryGetProperty("mimeType", out var mime)
                    ? mime.GetString() == "image/jpeg" ? ".jpg" : ".png"
                    : ".png";
                return WriteTempImage(data, extension);
            }

            return null;
        }

        private static string WriteTempImage(byte[] bytes, string extension)
        {
            string folder = Path.Combine(Path.GetTempPath(), "VirtualPathCore", "Textures");
            Directory.CreateDirectory(folder);
            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            string path = Path.Combine(folder, hash + extension);
            if (!File.Exists(path))
                File.WriteAllBytes(path, bytes);
            return path;
        }

        private static string GetExtension(string uri, string fallback)
        {
            int comma = uri.IndexOf(',');
            string mime = comma > 0 ? uri[..comma] : uri;
            if (mime.Contains("image/jpeg", StringComparison.OrdinalIgnoreCase)) return ".jpg";
            if (mime.Contains("image/webp", StringComparison.OrdinalIgnoreCase)) return ".webp";
            if (mime.Contains("image/png", StringComparison.OrdinalIgnoreCase)) return ".png";
            return fallback;
        }

        private static byte[] DecodeDataUri(string uri)
        {
            int comma = uri.IndexOf(',');
            if (comma < 0)
                throw new InvalidDataException("Invalid data URI.");

            string payload = uri[(comma + 1)..];
            return uri[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)
                ? Convert.FromBase64String(payload)
                : Encoding.UTF8.GetBytes(Uri.UnescapeDataString(payload));
        }

        private static byte[][] ReadBuffers(JsonElement root, string baseDirectory, byte[]? glbBin)
        {
            if (!root.TryGetProperty("buffers", out var buffersElement))
                return Array.Empty<byte[]>();

            var result = new byte[buffersElement.GetArrayLength()][];
            int index = 0;
            foreach (var buffer in buffersElement.EnumerateArray())
            {
                if (buffer.TryGetProperty("uri", out var uriElement))
                {
                    string uri = uriElement.GetString() ?? "";
                    if (uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                    {
                        result[index] = DecodeDataUri(uri);
                    }
                    else
                    {
                        string path = Path.Combine(baseDirectory, Uri.UnescapeDataString(uri));
                        if (!File.Exists(path))
                            throw new FileNotFoundException($"glTF buffer not found: {path}");
                        result[index] = File.ReadAllBytes(path);
                    }
                }
                else
                {
                    result[index] = glbBin ?? Array.Empty<byte>();
                }
                index++;
            }

            return result;
        }

        private static (string json, byte[]? bin) ReadGlb(string filePath)
        {
            using var stream = File.OpenRead(filePath);
            using var reader = new BinaryReader(stream);
            uint magic = reader.ReadUInt32();
            uint version = reader.ReadUInt32();
            _ = reader.ReadUInt32();

            if (magic != 0x46546C67 || version != 2)
                throw new InvalidDataException("Only glTF 2.0 binary files are supported.");

            string? json = null;
            byte[]? bin = null;
            while (stream.Position + 8 <= stream.Length)
            {
                uint chunkLength = reader.ReadUInt32();
                uint chunkType = reader.ReadUInt32();
                byte[] data = reader.ReadBytes((int)chunkLength);
                if (data.Length != chunkLength)
                    throw new InvalidDataException("Truncated GLB chunk.");

                if (chunkType == 0x4E4F534A && json == null)
                    json = Encoding.UTF8.GetString(data).TrimEnd('\0', ' ');
                else if (chunkType == 0x004E4942 && bin == null)
                    bin = data;
            }

            if (string.IsNullOrWhiteSpace(json))
                throw new InvalidDataException("GLB file has no JSON chunk.");
            return (json, bin);
        }
    }

    private sealed class AccessorReader
    {
        private readonly JsonElement _root;
        private readonly byte[][] _buffers;

        public AccessorReader(JsonElement root, byte[][] buffers)
        {
            _root = root;
            _buffers = buffers;
        }

        public float[] ReadFloats(int accessorIndex, int components)
        {
            int componentType = GetComponentType(accessorIndex);
            if (componentType != 5126)
                throw new InvalidDataException($"Accessor {accessorIndex} is not FLOAT (componentType={componentType}).");

            var (buffer, start, stride, count) = GetAccessor(accessorIndex, components * sizeof(float));
            var result = new float[count * components];
            for (int i = 0; i < count; i++)
            {
                int offset = start + i * stride;
                for (int c = 0; c < components; c++)
                {
                    EnsureRange(buffer, offset + c * 4, 4);
                    result[i * components + c] = BinaryPrimitives.ReadSingleLittleEndian(buffer.AsSpan(offset + c * 4, 4));
                }
            }
            return result;
        }

        public uint[] ReadIndices(int accessorIndex)
        {
            int componentType = GetComponentType(accessorIndex);
            int size = componentType switch
            {
                5121 => 1,
                5123 => 2,
                5125 => 4,
                _ => throw new InvalidDataException($"Unsupported index component type: {componentType}")
            };

            var (buffer, start, stride, count) = GetAccessor(accessorIndex, size);
            var result = new uint[count];
            for (int i = 0; i < count; i++)
            {
                int offset = start + i * stride;
                EnsureRange(buffer, offset, size);
                result[i] = componentType switch
                {
                    5121 => buffer[offset],
                    5123 => BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(offset, 2)),
                    _ => BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(offset, 4))
                };
            }
            return result;
        }

        private int GetComponentType(int accessorIndex)
        {
            var accessors = GetAccessors();
            if (accessors.ValueKind != JsonValueKind.Array || accessorIndex < 0 || accessorIndex >= accessors.GetArrayLength())
                throw new InvalidDataException($"Accessor index out of range: {accessorIndex}");

            var accessor = accessors[accessorIndex];
            return accessor.TryGetProperty("componentType", out var type)
                ? type.GetInt32()
                : 5125;
        }

        private (byte[] buffer, int start, int stride, int count) GetAccessor(int accessorIndex, int componentSize)
        {
            var accessors = GetAccessors();
            if (accessors.ValueKind != JsonValueKind.Array || accessorIndex < 0 || accessorIndex >= accessors.GetArrayLength())
                throw new InvalidDataException($"Accessor index out of range: {accessorIndex}");

            var accessor = accessors[accessorIndex];
            if (!accessor.TryGetProperty("bufferView", out var viewElement))
                throw new InvalidDataException($"Accessor {accessorIndex} has no bufferView.");
            if (!accessor.TryGetProperty("count", out var countElement))
                throw new InvalidDataException($"Accessor {accessorIndex} has no count.");

            var bufferViews = _root.GetProperty("bufferViews");
            int viewIndex = viewElement.GetInt32();
            if (viewIndex < 0 || viewIndex >= bufferViews.GetArrayLength())
                throw new InvalidDataException($"bufferView index out of range: {viewIndex}");

            var view = bufferViews[viewIndex];
            int bufferIndex = view.GetProperty("buffer").GetInt32();
            if (bufferIndex < 0 || bufferIndex >= _buffers.Length)
                throw new InvalidDataException($"Buffer index out of range: {bufferIndex}");

            int viewOffset = view.TryGetProperty("byteOffset", out var viewOffsetElement) ? viewOffsetElement.GetInt32() : 0;
            int accessorOffset = accessor.TryGetProperty("byteOffset", out var accessorOffsetElement) ? accessorOffsetElement.GetInt32() : 0;
            int stride = view.TryGetProperty("byteStride", out var strideElement) ? strideElement.GetInt32() : 0;
            if (stride <= 0)
                stride = componentSize;

            int count = countElement.GetInt32();
            return (_buffers[bufferIndex], viewOffset + accessorOffset, stride, count);
        }

        private JsonElement GetAccessors()
            => _root.TryGetProperty("accessors", out var accessors)
                ? accessors
                : default;

        private static void EnsureRange(byte[] buffer, int offset, int length)
        {
            if (offset < 0 || length < 0 || offset + length > buffer.Length)
                throw new InvalidDataException("glTF accessor reads outside its buffer.");
        }
    }
}
