using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Services;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// Deterministic matcher between CAD placeholders (DXF block names + attributes, IFC / STEP component
/// names + class) and <see cref="EquipmentLibrary"/> models. Pure and UI-free.
/// <para>
/// Text is lower-cased and tokenized on non-alphanumeric separators and letter/digit boundaries
/// (<c>CNC_VMC850</c> → <c>cnc</c>, <c>vmc</c>, <c>850</c>; <c>VMC-850</c> → <c>vmc</c>, <c>850</c>).
/// A small bilingual synonym table expands common plant terms (<c>加工中心</c> → machining centre /
/// CNC / VMC, <c>CONVEYOR</c> → belt conveyor unless <c>ROLLER</c> is present, …). Each query token
/// contributes its weight when it is found in the model's id (1.0), tags (0.9), name (0.8) or
/// category (0.5); the score is the weighted coverage of all query tokens in <c>[0, 1]</c>.
/// </para>
/// <para>
/// Decision: the top candidate must reach <see cref="DefaultThreshold"/> and lead the runner-up by at
/// least <see cref="DefaultAmbiguityMargin"/>; otherwise the result is unmatched with reason
/// <c>ambiguous</c> or <c>below_threshold</c>. Ties are resolved deterministically by library order.
/// </para>
/// </summary>
public static class CadPlacementMatcher
{
    public const double DefaultThreshold = 0.5;
    public const double DefaultAmbiguityMargin = 0.15;

    private const double WeightId = 1.0;
    private const double WeightTag = 0.9;
    private const double WeightName = 0.8;
    private const double WeightCategory = 0.5;
    private const double WeightAlias = 0.85;
    private const double WeightSecondary = 0.5;
    private const double ScoreEpsilon = 1e-9;

    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        "eq", "equipment", "equip", "block", "insert", "the", "of", "and", "for", "ifc", "step", "stp", "dxf", "dwg",
        "component", "assembly", "part", "layer", "placeholder", "unknown", "custom", "generic", "root"
    };

    private static readonly HashSet<string> TypeAttributeKeys = new(StringComparer.Ordinal)
    {
        "type", "model", "class", "category", "kind", "equipment", "equip"
    };

    /// <summary>Bilingual concept expansions applied to primary name tokens (token → extra query tokens).</summary>
    private static readonly Dictionary<string, string[]> Aliases = new(StringComparer.Ordinal)
    {
        ["加工中心"] = new[] { "machining", "center", "cnc", "vmc" },
        ["数控"] = new[] { "cnc" },
        ["车床"] = new[] { "cnc", "lathe" },
        ["数控车床"] = new[] { "cnc", "lathe" },
        ["铣床"] = new[] { "cnc", "vmc" },
        ["输送"] = new[] { "conveyor", "belt" },
        ["输送带"] = new[] { "conveyor", "belt" },
        ["输送机"] = new[] { "conveyor", "belt" },
        ["输送线"] = new[] { "conveyor", "belt" },
        ["传送带"] = new[] { "conveyor", "belt" },
        ["传送线"] = new[] { "conveyor", "belt" },
        ["皮带"] = new[] { "conveyor", "belt" },
        ["皮带线"] = new[] { "conveyor", "belt" },
        ["流水线"] = new[] { "conveyor", "belt" },
        ["滚筒"] = new[] { "conveyor", "roller" },
        ["滚筒线"] = new[] { "conveyor", "roller" },
        ["滚筒输送线"] = new[] { "conveyor", "roller" },
        ["滚筒输送机"] = new[] { "conveyor", "roller" },
        ["辊筒"] = new[] { "conveyor", "roller" },
        ["皮带输送线"] = new[] { "conveyor", "belt" },
        ["皮带输送机"] = new[] { "conveyor", "belt" },
        ["视觉"] = new[] { "vision", "inspection" },
        ["视觉检测"] = new[] { "vision", "inspection" },
        ["检测"] = new[] { "vision", "inspection" },
        ["检测站"] = new[] { "vision", "inspection" },
        ["质检"] = new[] { "vision", "inspection" },
        ["质检站"] = new[] { "vision", "inspection" },
        ["分拣"] = new[] { "sorter", "delta" },
        ["分拣机"] = new[] { "sorter", "delta" },
        ["分选"] = new[] { "sorter", "delta" },
        ["码垛"] = new[] { "robot", "palletizer" },
        ["码垛机"] = new[] { "robot", "palletizer" },
        ["码垛机器人"] = new[] { "robot", "palletizer" },
        ["机器人"] = new[] { "robot", "palletizer" },
        ["机械手"] = new[] { "robot", "palletizer" },
        ["机械臂"] = new[] { "robot", "palletizer" },
        ["缠绕"] = new[] { "wrapper", "stretch" },
        ["缠绕机"] = new[] { "wrapper", "stretch" },
        ["打包机"] = new[] { "wrapper", "stretch" },
        ["打包"] = new[] { "wrapper", "stretch" },
        ["裹膜机"] = new[] { "wrapper", "stretch" },
        ["清洗"] = new[] { "washer", "ultrasonic" },
        ["清洗机"] = new[] { "washer", "ultrasonic" },
        ["超声波"] = new[] { "washer", "ultrasonic" },
        ["超声波清洗"] = new[] { "washer", "ultrasonic" },
        ["超声清洗"] = new[] { "washer", "ultrasonic" },
        ["打标"] = new[] { "marker", "laser" },
        ["打标机"] = new[] { "marker", "laser" },
        ["激光"] = new[] { "marker", "laser" },
        ["激光打标"] = new[] { "marker", "laser" },
        ["镭雕"] = new[] { "marker", "laser" },
        ["镭雕机"] = new[] { "marker", "laser" },
        ["装箱"] = new[] { "packer", "carton" },
        ["装箱机"] = new[] { "packer", "carton" },
        ["装盒"] = new[] { "packer", "carton" },
        ["装盒机"] = new[] { "packer", "carton" },
        ["包装机"] = new[] { "packer", "carton" },
        ["conveyor"] = new[] { "belt" }
    };

    private static readonly string[] RollerMarkers = { "roller", "滚筒", "滚筒线", "辊筒", "滚筒输送线", "滚筒输送机" };

    // ---------- public API ----------

    /// <summary>Match a DXF block placeholder (block name + ATTRIB values whose keys look like type/model/class/category).</summary>
    public static CadMatchResult Match(CadBlockPlaceholder placeholder, EquipmentLibrary? library,
        double threshold = DefaultThreshold, double ambiguityMargin = DefaultAmbiguityMargin)
    {
        ArgumentNullException.ThrowIfNull(placeholder);
        return Match(placeholder.BlockName, library, null, placeholder.Attributes, threshold, ambiguityMargin);
    }

    /// <summary>Match a CAD node (IFC / STEP component name + class name).</summary>
    public static CadMatchResult Match(CadNode node, EquipmentLibrary? library,
        double threshold = DefaultThreshold, double ambiguityMargin = DefaultAmbiguityMargin)
    {
        ArgumentNullException.ThrowIfNull(node);
        return Match(node.Name, library, node.ClassName, null, threshold, ambiguityMargin);
    }

    /// <summary>
    /// Match free text (placeholder name, optional class name and attributes) against every model in
    /// <paramref name="library"/>. Never throws for null / empty input; returns an unmatched result
    /// with a stable <see cref="CadMatchResult.Reason"/>.
    /// </summary>
    public static CadMatchResult Match(
        string? sourceName,
        EquipmentLibrary? library,
        string? className = null,
        IEnumerable<KeyValuePair<string, string>>? attributes = null,
        double threshold = DefaultThreshold,
        double ambiguityMargin = DefaultAmbiguityMargin)
    {
        string displayName = (sourceName ?? "").Trim();
        var models = (library?.Models ?? new List<EquipmentModelDefinition>()).Where(m => m != null).ToList();
        if (models.Count == 0)
        {
            return new CadMatchResult
            {
                SourceName = displayName,
                Reason = CadMatchReasons.EmptyLibrary
            };
        }

        Dictionary<string, double> query = BuildQuery(sourceName, className, attributes);
        if (query.Count == 0)
        {
            return new CadMatchResult
            {
                SourceName = displayName,
                Reason = CadMatchReasons.NoTokens
            };
        }

        double totalWeight = query.Values.Sum();
        var scored = new List<(int Index, EquipmentModelDefinition Model, double Score)>();
        for (int i = 0; i < models.Count; i++)
        {
            double score = ScoreModel(models[i], query, totalWeight);
            if (score > 0.0)
                scored.Add((i, models[i], score));
        }

        var ranked = scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Index)
            .ToList();

        var candidates = ranked
            .Select(s => new CadMatchCandidate { ModelId = s.Model.Id, ModelName = s.Model.Name, Score = s.Score })
            .ToList();

        if (ranked.Count == 0)
        {
            return new CadMatchResult
            {
                SourceName = displayName,
                Score = 0.0,
                Confidence = 0.0,
                Margin = 0.0,
                Reason = CadMatchReasons.BelowThreshold,
                Candidates = candidates
            };
        }

        (_, EquipmentModelDefinition top, double topScore) = ranked[0];
        double secondScore = ranked.Count > 1 ? ranked[1].Score : 0.0;
        double margin = topScore - secondScore;

        bool belowThreshold = topScore + ScoreEpsilon < threshold;
        bool ambiguous = ranked.Count > 1 && margin + ScoreEpsilon < ambiguityMargin;

        if (belowThreshold)
        {
            return new CadMatchResult
            {
                SourceName = displayName,
                Score = topScore,
                Confidence = topScore,
                Margin = margin,
                Reason = CadMatchReasons.BelowThreshold,
                Candidates = candidates
            };
        }

        if (ambiguous)
        {
            return new CadMatchResult
            {
                SourceName = displayName,
                Score = topScore,
                Confidence = topScore,
                Margin = margin,
                Reason = CadMatchReasons.Ambiguous,
                Candidates = candidates
            };
        }

        return new CadMatchResult
        {
            SourceName = displayName,
            Model = top,
            ModelId = top.Id,
            Score = topScore,
            Confidence = topScore,
            Margin = margin,
            Reason = CadMatchReasons.Matched,
            Candidates = candidates
        };
    }

    // ---------- tokenization + query ----------

    /// <summary>
    /// Lower-case and split <paramref name="text"/> on non-alphanumeric characters and on transitions
    /// between ASCII letters, digits and CJK characters (<c>CNC_VMC850</c> → <c>cnc</c>, <c>vmc</c>, <c>850</c>;
    /// <c>加工中心</c> stays one token). Deterministic and culture-invariant.
    /// </summary>
    public static IReadOnlyList<string> Tokenize(string? text)
    {
        var tokens = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return tokens;

        var current = new StringBuilder();
        int currentClass = 0; // 0 none, 1 ASCII letter, 2 digit, 3 CJK

        void Flush()
        {
            if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
            currentClass = 0;
        }

        foreach (char raw in text)
        {
            char c = char.ToLowerInvariant(raw);
            int cls = CharClass(c);
            if (cls == 0)
            {
                Flush();
                continue;
            }
            if (currentClass != 0 && cls != currentClass)
                Flush();
            current.Append(c);
            currentClass = cls;
        }
        Flush();
        return tokens;
    }

    private static int CharClass(char c)
    {
        if (c >= 'a' && c <= 'z') return 1;
        if (c >= '0' && c <= '9') return 2;
        if (c >= 0x2E80) return 3; // CJK radicals, kana, ideographs, hangul, full-width forms
        if (char.IsLetter(c)) return 1;
        if (char.IsDigit(c)) return 2;
        return 0;
    }

    private static Dictionary<string, double> BuildQuery(string? sourceName, string? className, IEnumerable<KeyValuePair<string, string>>? attributes)
    {
        // Seed tokens: block / component name (weight 1.0), then class name and type-like attributes (weight 0.5).
        var seeds = new Dictionary<string, double>(StringComparer.Ordinal);

        void AddSeed(string token, double weight)
        {
            if (string.IsNullOrEmpty(token) || IsStopWord(token))
                return;
            if (!seeds.TryGetValue(token, out double existing) || weight > existing)
                seeds[token] = weight;
        }

        foreach (string token in Tokenize(sourceName).Where(t => !IsStopWord(t)).Distinct(StringComparer.Ordinal))
            AddSeed(token, 1.0);

        if (!string.IsNullOrWhiteSpace(className))
        {
            foreach (string token in Tokenize(className))
                AddSeed(token, WeightSecondary);
        }

        if (attributes != null)
        {
            foreach (KeyValuePair<string, string> pair in attributes)
            {
                if (string.IsNullOrWhiteSpace(pair.Value) || !IsTypeAttributeKey(pair.Key)) continue;
                foreach (string token in Tokenize(pair.Value))
                    AddSeed(token, WeightSecondary);
            }
        }

        // Bilingual alias expansion applies to every seed token (e.g. CONVEYOR → belt conveyor unless ROLLER is present).
        var query = new Dictionary<string, double>(seeds, StringComparer.Ordinal);
        bool hasRoller = RollerMarkers.Any(seeds.ContainsKey);
        foreach (KeyValuePair<string, double> seed in seeds)
        {
            if (!Aliases.TryGetValue(seed.Key, out string[]? expansion)) continue;
            foreach (string extra in expansion)
            {
                if (hasRoller && extra == "belt") continue;
                if (IsStopWord(extra)) continue;
                double weight = seed.Value * WeightAlias;
                if (!query.TryGetValue(extra, out double existing) || weight > existing)
                    query[extra] = weight;
            }
        }

        return query;
    }

    private static bool IsStopWord(string token)
        => StopWords.Contains(token) || (token.Length == 1 && token[0] >= 'a' && token[0] <= 'z');

    private static bool IsTypeAttributeKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        foreach (string token in Tokenize(key))
        {
            if (TypeAttributeKeys.Contains(token))
                return true;
        }
        return false;
    }

    private static double ScoreModel(EquipmentModelDefinition model, Dictionary<string, double> query, double totalWeight)
    {
        if (totalWeight <= 0.0) return 0.0;

        string baseId = model.BaseId;
        if (string.IsNullOrEmpty(baseId))
        {
            string rawId = model.Id ?? "";
            int at = rawId.IndexOf('@');
            baseId = at >= 0 ? rawId.Substring(0, at) : rawId;
        }

        HashSet<string> idTokens = new(Tokenize(baseId), StringComparer.Ordinal);
        HashSet<string> tagTokens = new(Tokenize(string.Join(" ", model.Tags ?? new List<string>())), StringComparer.Ordinal);
        HashSet<string> nameTokens = new(Tokenize(model.Name), StringComparer.Ordinal);
        HashSet<string> categoryTokens = new(Tokenize(model.Category), StringComparer.Ordinal);

        double matched = 0.0;
        foreach (KeyValuePair<string, double> pair in query)
        {
            string token = pair.Key;
            double weight = 0.0;
            if (idTokens.Contains(token)) weight = WeightId;
            if (tagTokens.Contains(token) && WeightTag > weight) weight = WeightTag;
            if (nameTokens.Contains(token) && WeightName > weight) weight = WeightName;
            if (categoryTokens.Contains(token) && WeightCategory > weight) weight = WeightCategory;
            if (weight > 0.0)
                matched += pair.Value * weight;
        }
        return matched / totalWeight;
    }

    /// <summary>Format a confidence score as a percentage string (e.g. <c>92%</c>), invariant culture.</summary>
    public static string FormatConfidence(double confidence)
        => Math.Round(Math.Clamp(confidence, 0.0, 1.0) * 100.0).ToString("0", CultureInfo.InvariantCulture) + "%";
}
