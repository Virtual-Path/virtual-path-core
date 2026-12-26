using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Equipment;

namespace VirtualPathCore.Services;

/// <summary>
/// Equipment model library backed by a manifest JSON file (<c>equipment-library.json</c>). Provides
/// manifest load/save, validation, version-aware lookup (exact or latest), add/update/remove, category /
/// tag / text search, content-hash computation and semantic version bumps.
/// </summary>
/// <remarks>
/// Relative <see cref="EquipmentModelDefinition.Source"/> paths and thumbnail paths are resolved against
/// <see cref="BaseDirectory"/> (the directory of the manifest that was loaded or saved). <c>builtin:</c>
/// sources are checked against <see cref="BuiltinEquipmentSources"/>.
/// </remarks>
public sealed class EquipmentLibrary
{
    public const string CurrentSchemaVersion = "1.0";
    public const string DefaultFileName = "equipment-library.json";

    public string SchemaVersion { get; set; } = CurrentSchemaVersion;
    public string Name { get; set; } = "Virtual Path Equipment Library";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Description { get; set; }

    public List<EquipmentModelDefinition> Models { get; set; } = new();

    /// <summary>Directory used to resolve relative source paths; set by <see cref="Load"/> / <see cref="Save"/>.</summary>
    [JsonIgnore]
    public string? BaseDirectory { get; set; }

    /// <summary>Starter manifest shipped with the application (<c>Resources/Equipment/equipment-library.json</c> next to the binaries).</summary>
    public static string DefaultManifestPath => Path.Combine(AppContext.BaseDirectory, "Resources", "Equipment", DefaultFileName);

    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public static JsonSerializerOptions CreateJsonOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    // ---------- persistence ----------

    public static EquipmentLibrary LoadDefault() => Load(DefaultManifestPath);

    public static EquipmentLibrary Load(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException("Equipment library manifest not found.", path);
        var library = FromJson(File.ReadAllText(path));
        library.BaseDirectory = Path.GetDirectoryName(Path.GetFullPath(path));
        return library;
    }

    public static EquipmentLibrary FromJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
            throw new InvalidDataException("The equipment library manifest is empty.");
        var library = JsonSerializer.Deserialize<EquipmentLibrary>(json, JsonOptions)
                      ?? throw new InvalidDataException("The equipment library manifest is empty or invalid.");
        library.Normalize();
        return library;
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public void Save(string path)
    {
        string fullPath = Path.GetFullPath(path);
        string? directory = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        File.WriteAllText(fullPath, ToJson(), new UTF8Encoding(false));
        BaseDirectory = directory;
    }

    /// <summary>Repair null collections / fields after loading a hand-edited manifest.</summary>
    public void Normalize()
    {
        Models ??= new List<EquipmentModelDefinition>();
        Models.RemoveAll(m => m == null);
        foreach (var model in Models)
            NormalizeModel(model);
    }

    // ---------- validation ----------

    /// <summary>
    /// Validate ids (format, uniqueness, version agreement), names/categories, sources (known builtin or
    /// existing relative .glb/.gltf file), footprint sizes, clearance, tags and content hashes.
    /// Relative paths are checked against <paramref name="baseDirectory"/> when given, otherwise <see cref="BaseDirectory"/>.
    /// </summary>
    public IReadOnlyList<ValidationIssue> Validate(string? baseDirectory = null)
    {
        var issues = new List<ValidationIssue>();
        string dir = EffectiveBaseDirectory(baseDirectory);

        if (SchemaVersion != CurrentSchemaVersion)
            issues.Add(new ValidationIssue("unsupported_schema_version", "schemaVersion",
                $"Expected schemaVersion '{CurrentSchemaVersion}' but found '{SchemaVersion}'."));

        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        var models = Models ?? new List<EquipmentModelDefinition>();
        for (int i = 0; i < models.Count; i++)
        {
            var model = models[i];
            string path = $"models[{i}]";
            if (model == null)
            {
                issues.Add(new ValidationIssue("model_required", path, "Model entry is null."));
                continue;
            }
            ValidateModel(model, path, issues, seenIds, dir);
        }
        return issues;
    }

    public bool IsValid(string? baseDirectory = null) => Validate(baseDirectory).Count == 0;

    public void EnsureValid(string? baseDirectory = null)
    {
        var issues = Validate(baseDirectory);
        if (issues.Count > 0) throw new EquipmentLibraryValidationException(issues);
    }

    // ---------- lookup ----------

    /// <summary>
    /// Resolve a model by full <c>base@version</c> id, or by base id without version (returns the highest
    /// semantic version). Returns null when nothing matches or the id is not parseable.
    /// </summary>
    public EquipmentModelDefinition? Find(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || Models == null) return null;
        if (!EquipmentModelId.TryParse(id, out string baseId, out string? version)) return null;

        if (version != null)
            return Models.FirstOrDefault(m => m != null && m.Id == id);

        EquipmentModelDefinition? best = null;
        foreach (var model in Models)
        {
            if (model == null) continue;
            if (!EquipmentModelId.TryParse(model.Id, out string modelBase, out string? modelVersion)) continue;
            if (modelVersion == null || modelBase != baseId) continue;
            if (best == null || EquipmentModelId.CompareVersions(modelVersion, VersionOf(best)) > 0)
                best = model;
        }
        return best;
    }

    public bool TryFind(string? id, out EquipmentModelDefinition definition)
    {
        definition = Find(id)!;
        return definition != null;
    }

    public bool Contains(string? id) => Find(id) != null;

    /// <summary>All versions of a base id ordered ascending by semantic version.</summary>
    public IReadOnlyList<EquipmentModelDefinition> FindAll(string? baseId)
    {
        if (string.IsNullOrWhiteSpace(baseId) || !EquipmentModelId.TryParse(baseId, out string normalizedBase, out string? version))
            return Array.Empty<EquipmentModelDefinition>();
        if (version != null)
        {
            var exact = Find(baseId);
            return exact == null ? Array.Empty<EquipmentModelDefinition>() : new[] { exact };
        }

        return (Models ?? new List<EquipmentModelDefinition>())
            .Where(m => m != null
                        && EquipmentModelId.TryParse(m.Id, out string b, out string? v)
                        && v != null && b == normalizedBase)
            .OrderBy(VersionOf, Comparer<string>.Create(EquipmentModelId.CompareVersions))
            .ToList();
    }

    // ---------- search ----------

    /// <summary>
    /// Filter models by category (case-insensitive equality), tags (all by default, or any when
    /// <paramref name="matchAllTags"/> is false) and free text over id / name / category / description / tags.
    /// </summary>
    public IReadOnlyList<EquipmentModelDefinition> Search(
        string? category = null,
        IEnumerable<string>? tags = null,
        string? text = null,
        bool matchAllTags = true,
        bool latestOnly = false)
    {
        IEnumerable<EquipmentModelDefinition> query = (Models ?? new List<EquipmentModelDefinition>()).Where(m => m != null);

        if (!string.IsNullOrWhiteSpace(category))
            query = query.Where(m => string.Equals(m.Category, category, StringComparison.OrdinalIgnoreCase));

        var tagList = tags?.Where(t => !string.IsNullOrWhiteSpace(t)).ToList();
        if (tagList != null && tagList.Count > 0)
        {
            query = query.Where(m =>
            {
                var modelTags = m.Tags ?? new List<string>();
                return matchAllTags
                    ? tagList.All(t => modelTags.Any(mt => string.Equals(mt, t, StringComparison.OrdinalIgnoreCase)))
                    : tagList.Any(t => modelTags.Any(mt => string.Equals(mt, t, StringComparison.OrdinalIgnoreCase)));
            });
        }

        if (!string.IsNullOrWhiteSpace(text))
        {
            string needle = text.Trim();
            query = query.Where(m =>
                (m.Id?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.Name?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.Category?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.Description?.Contains(needle, StringComparison.OrdinalIgnoreCase) ?? false)
                || (m.Tags?.Any(t => t != null && t.Contains(needle, StringComparison.OrdinalIgnoreCase)) ?? false));
        }

        var results = query.ToList();
        if (latestOnly && results.Count > 1)
        {
            var keep = new HashSet<EquipmentModelDefinition>();
            foreach (var group in results.GroupBy(m => m.BaseId, StringComparer.Ordinal))
            {
                EquipmentModelDefinition? best = null;
                foreach (var model in group)
                {
                    if (best == null || EquipmentModelId.CompareVersions(VersionOf(model), VersionOf(best)) > 0)
                        best = model;
                }
                if (best != null) keep.Add(best);
            }
            results = results.Where(keep.Contains).ToList();
        }
        return results;
    }

    // ---------- custom model mutations ----------

    /// <summary>
    /// Add a new model or replace an existing entry with the same full id. The content hash is always
    /// recomputed first; invalid definitions throw <see cref="EquipmentLibraryValidationException"/> without
    /// modifying the library. Different versions of the same base id coexist.
    /// </summary>
    public EquipmentModelDefinition AddOrUpdate(EquipmentModelDefinition definition, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        NormalizeModel(definition);
        string dir = EffectiveBaseDirectory(baseDirectory);
        definition.ContentHash = ComputeContentHash(definition, dir);

        var issues = new List<ValidationIssue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (Models != null)
        {
            foreach (var existing in Models)
                if (existing != null && existing.Id != definition.Id) seen.Add(existing.Id);
        }
        ValidateModel(definition, "model", issues, seen, dir);
        if (issues.Count > 0) throw new EquipmentLibraryValidationException(issues);

        Models ??= new List<EquipmentModelDefinition>();
        int index = Models.FindIndex(m => m != null && m.Id == definition.Id);
        if (index >= 0) Models[index] = definition;
        else Models.Add(definition);
        return definition;
    }

    /// <summary>
    /// Remove a model. With a versioned id only that version is removed; with a base id (no version) all
    /// versions of that model are removed. Returns true when at least one entry was removed.
    /// </summary>
    public bool Remove(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || Models == null) return false;
        if (EquipmentModelId.TryParse(id, out string baseId, out string? version) && version != null)
            return Models.RemoveAll(m => m != null && m.Id == id) > 0;
        string target = EquipmentModelId.TryParse(id, out baseId, out _) ? baseId : id;
        return Models.RemoveAll(m => m != null && m.BaseId == target) > 0;
    }

    // ---------- content hashes ----------

    /// <summary>
    /// SHA-256 hex digest (lowercase) of the referenced model file when <see cref="EquipmentModelDefinition.Source"/>
    /// is an existing relative <c>.glb</c>/<c>.gltf</c> path; otherwise a deterministic hash of the model metadata
    /// (id, name, category, source, footprint, clearance, sorted tags, version, description).
    /// </summary>
    public string ComputeContentHash(EquipmentModelDefinition definition, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return ComputeContentHashCore(definition, EffectiveBaseDirectory(baseDirectory));
    }

    /// <summary>Deterministic SHA-256 hex of the model metadata (used for builtin sources and missing files).</summary>
    public static string ComputeMetadataHash(EquipmentModelDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var footprint = definition.Footprint ?? new EquipmentFootprint();
        var builder = new StringBuilder(256);
        void Add(string key, string value) => builder.Append(key).Append('=').Append(value).Append('\n');

        Add("id", definition.Id ?? "");
        Add("name", definition.Name ?? "");
        Add("category", definition.Category ?? "");
        Add("source", definition.Source ?? "");
        Add("footprint", FormatFloat(footprint.Width) + "," + FormatFloat(footprint.Depth) + "," + FormatFloat(footprint.Height));
        Add("clearance", FormatFloat(definition.Clearance));
        Add("tags", string.Join(",", (definition.Tags ?? new List<string>()).OrderBy(t => t ?? "", StringComparer.Ordinal)));
        Add("version", definition.Version ?? "");
        Add("description", definition.Description ?? "");
        return ToHex(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    /// <summary>Recompute and store <see cref="EquipmentModelDefinition.ContentHash"/>; returns the new hash.</summary>
    public string RefreshContentHash(EquipmentModelDefinition definition, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        string hash = ComputeContentHash(definition, baseDirectory);
        definition.ContentHash = hash;
        return hash;
    }

    /// <summary>Recompute every model's content hash; returns how many hashes changed.</summary>
    public int RefreshContentHashes(string? baseDirectory = null)
    {
        int changed = 0;
        if (Models == null) return 0;
        foreach (var model in Models)
        {
            if (model == null) continue;
            string hash = ComputeContentHash(model, baseDirectory);
            if (!string.Equals(model.ContentHash, hash, StringComparison.Ordinal))
            {
                model.ContentHash = hash;
                changed++;
            }
        }
        return changed;
    }

    // ---------- versioning ----------

    /// <summary>
    /// Return a copy of <paramref name="definition"/> with the next major / minor / patch version, an updated
    /// <c>baseId@version</c> id and a refreshed content hash. Does not modify the library or the input object.
    /// </summary>
    public EquipmentModelDefinition BumpVersion(EquipmentModelDefinition definition, EquipmentVersionBump bump = EquipmentVersionBump.Patch, string? baseDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!EquipmentModelId.TryParse(definition.Id, out string baseId, out string? idVersion) || idVersion == null)
            throw new ArgumentException($"Cannot bump version: invalid equipment model id '{definition.Id}'.", nameof(definition));

        string current = EquipmentModelId.IsValidVersion(definition.Version) && definition.Version == idVersion
            ? definition.Version
            : idVersion;
        string nextVersion = EquipmentVersioning.Bump(current, bump);
        var bumped = definition.Clone();
        bumped.Version = nextVersion;
        bumped.Id = EquipmentModelId.Format(baseId, nextVersion);
        bumped.ContentHash = ComputeContentHash(bumped, baseDirectory);
        return bumped;
    }

    /// <summary>
    /// Bump the version of the model resolved by <paramref name="id"/> and register the new version alongside
    /// the existing one (older versions stay resolvable for reproducibility). Returns the new definition.
    /// </summary>
    public EquipmentModelDefinition PublishNewVersion(string id, EquipmentVersionBump bump = EquipmentVersionBump.Patch, string? baseDirectory = null)
    {
        var current = Find(id) ?? throw new KeyNotFoundException($"Equipment model '{id}' was not found.");
        var bumped = BumpVersion(current, bump, baseDirectory);
        return AddOrUpdate(bumped, baseDirectory);
    }

    // ---------- internals ----------

    private string EffectiveBaseDirectory(string? baseDirectory)
    {
        if (!string.IsNullOrWhiteSpace(baseDirectory)) return Path.GetFullPath(baseDirectory);
        if (!string.IsNullOrWhiteSpace(BaseDirectory)) return Path.GetFullPath(BaseDirectory);
        return Directory.GetCurrentDirectory();
    }

    private static void NormalizeModel(EquipmentModelDefinition model)
    {
        model.Id ??= "";
        model.Name ??= "";
        model.Category ??= "";
        model.Source ??= "";
        model.Version ??= "";
        model.ContentHash ??= "";
        model.Footprint ??= new EquipmentFootprint();
        model.Tags ??= new List<string>();
        model.Tags.RemoveAll(t => t == null);
    }

    private static string VersionOf(EquipmentModelDefinition model)
        => EquipmentModelId.TryParse(model.Id, out _, out string? version) && version != null ? version : model.Version ?? "";

    private static void ValidateModel(EquipmentModelDefinition model, string path, List<ValidationIssue> issues, HashSet<string> seenIds, string baseDirectory)
    {
        bool hashCheckSafe = true;

        // Id + Version
        if (string.IsNullOrWhiteSpace(model.Id))
        {
            issues.Add(new ValidationIssue("id_required", path + ".id", "Model id is required."));
            hashCheckSafe = false;
        }
        else if (!EquipmentModelId.TryParse(model.Id, out _, out string? idVersion) || idVersion == null)
        {
            issues.Add(new ValidationIssue("id_invalid", path + ".id", $"Model id '{model.Id}' must be '<baseId>@<major>.<minor>.<patch>'."));
            hashCheckSafe = false;
        }
        else
        {
            if (!seenIds.Add(model.Id))
                issues.Add(new ValidationIssue("duplicate_id", path + ".id", $"Model id '{model.Id}' is defined more than once."));
            if (!EquipmentModelId.IsValidVersion(model.Version))
                issues.Add(new ValidationIssue("version_invalid", path + ".version", $"Version '{model.Version}' must be major.minor.patch."));
            else if (model.Version != idVersion)
                issues.Add(new ValidationIssue("version_mismatch", path + ".version", $"Version '{model.Version}' does not match the id suffix '@{idVersion}'."));
        }

        if (string.IsNullOrWhiteSpace(model.Name))
            issues.Add(new ValidationIssue("name_required", path + ".name", "Model name is required."));
        if (string.IsNullOrWhiteSpace(model.Category))
            issues.Add(new ValidationIssue("category_required", path + ".category", "Model category is required."));

        // Source
        if (string.IsNullOrWhiteSpace(model.Source))
        {
            issues.Add(new ValidationIssue("source_required", path + ".source", "Model source is required (builtin:... or a relative .glb/.gltf path)."));
            hashCheckSafe = false;
        }
        else if (EquipmentSources.IsBuiltin(model.Source))
        {
            if (!BuiltinEquipmentSources.IsKnown(model.Source))
            {
                issues.Add(new ValidationIssue("source_unknown_builtin", path + ".source", $"Unknown builtin source '{model.Source}'. See BuiltinEquipmentSources.All for valid ids."));
                hashCheckSafe = false;
            }
        }
        else if (!EquipmentSources.IsSafeRelativePath(model.Source))
        {
            issues.Add(new ValidationIssue("source_path_invalid", path + ".source", $"Source path '{model.Source}' must be relative to the manifest directory and must not contain '..'."));
            hashCheckSafe = false;
        }
        else if (!EquipmentSources.IsSupportedModelFile(model.Source))
        {
            issues.Add(new ValidationIssue("source_extension_invalid", path + ".source", $"Source '{model.Source}' must be a .glb or .gltf file."));
            hashCheckSafe = false;
        }
        else if (!TryResolveExistingFile(model.Source, baseDirectory, out _))
        {
            issues.Add(new ValidationIssue("source_file_missing", path + ".source", $"Referenced model file '{model.Source}' was not found relative to '{baseDirectory}'."));
            hashCheckSafe = false;
        }

        // Thumbnail (optional)
        if (model.ThumbnailPath != null)
        {
            if (!EquipmentSources.IsSafeRelativePath(model.ThumbnailPath))
                issues.Add(new ValidationIssue("thumbnail_path_invalid", path + ".thumbnailPath", $"Thumbnail path '{model.ThumbnailPath}' must be relative to the manifest directory and must not contain '..'."));
            else if (!TryResolveExistingFile(model.ThumbnailPath, baseDirectory, out _))
                issues.Add(new ValidationIssue("thumbnail_file_missing", path + ".thumbnailPath", $"Referenced thumbnail '{model.ThumbnailPath}' was not found relative to '{baseDirectory}'."));
        }

        // Footprint + clearance
        if (model.Footprint == null)
        {
            issues.Add(new ValidationIssue("footprint_required", path + ".footprint", "Footprint is required."));
            hashCheckSafe = false;
        }
        else
        {
            CheckSize(model.Footprint.Width, path + ".footprint.width", "Width", issues);
            CheckSize(model.Footprint.Depth, path + ".footprint.depth", "Depth", issues);
            CheckSize(model.Footprint.Height, path + ".footprint.height", "Height", issues);
        }
        if (!float.IsFinite(model.Clearance) || model.Clearance < 0f)
            issues.Add(new ValidationIssue("clearance_invalid", path + ".clearance", "Clearance must be a finite number >= 0 mm."));

        // Tags
        if (model.Tags != null)
        {
            var seenTags = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < model.Tags.Count; i++)
            {
                string? tag = model.Tags[i];
                if (string.IsNullOrWhiteSpace(tag))
                    issues.Add(new ValidationIssue("tag_invalid", $"{path}.tags[{i}]", "Tag must not be empty."));
                else if (tag.Length > 64)
                    issues.Add(new ValidationIssue("tag_invalid", $"{path}.tags[{i}]", "Tag must be at most 64 characters."));
                else if (!seenTags.Add(tag))
                    issues.Add(new ValidationIssue("tag_duplicate", $"{path}.tags[{i}]", $"Tag '{tag}' is listed more than once."));
            }
        }

        // Content hash (only compare against the computed value when the rest of the model is structurally usable)
        if (!EquipmentSources.IsValidSha256Hex(model.ContentHash))
            issues.Add(new ValidationIssue("content_hash_invalid", path + ".contentHash", "ContentHash must be a 64-character lowercase SHA-256 hex digest."));
        else if (hashCheckSafe)
        {
            string expected = ComputeContentHashCore(model, baseDirectory);
            if (!string.Equals(model.ContentHash, expected, StringComparison.Ordinal))
                issues.Add(new ValidationIssue("content_hash_mismatch", path + ".contentHash", "ContentHash is stale; recompute it with RefreshContentHash / RefreshContentHashes."));
        }
    }

    private static string ComputeContentHashCore(EquipmentModelDefinition definition, string baseDirectory)
    {
        if (EquipmentSources.IsPathBased(definition.Source) && EquipmentSources.IsSafeRelativePath(definition.Source)
            && TryResolveExistingFile(definition.Source!, baseDirectory, out string fullPath))
        {
            try
            {
                return ToHex(SHA256.HashData(File.ReadAllBytes(fullPath)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Fall back to metadata hash.
            }
        }
        return ComputeMetadataHash(definition);
    }

    private static void CheckSize(float value, string path, string label, List<ValidationIssue> issues)
    {
        if (!float.IsFinite(value) || value < 0f)
            issues.Add(new ValidationIssue("footprint_invalid", path, $"{label} must be a finite number >= 0 mm."));
    }

    private static bool TryResolveExistingFile(string relativePath, string baseDirectory, out string fullPath)
    {
        fullPath = "";
        try
        {
            fullPath = EquipmentSources.ResolvePath(relativePath, baseDirectory);
            return File.Exists(fullPath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static string FormatFloat(float value) => value.ToString("R", CultureInfo.InvariantCulture);

    private static string ToHex(byte[] hash) => Convert.ToHexString(hash).ToLowerInvariant();
}
