using System;
using System.Collections.Generic;
using VirtualPathCore.Models.Equipment;

namespace VirtualPathCore.Models.Cad;

/// <summary>Stable match result reasons returned by <c>CadPlacementMatcher</c>.</summary>
public static class CadMatchReasons
{
    public const string Matched = "matched";
    public const string Ambiguous = "ambiguous";
    public const string BelowThreshold = "below_threshold";
    public const string NoTokens = "no_tokens";
    public const string EmptyLibrary = "empty_library";
}

/// <summary>One ranked equipment library candidate for a CAD placeholder.</summary>
public sealed class CadMatchCandidate
{
    public string ModelId { get; set; } = "";
    public string ModelName { get; set; } = "";
    public double Score { get; set; }
}

/// <summary>
/// Result of matching a CAD placeholder (block name / IFC component name / attributes) against the
/// equipment library. <see cref="ModelId"/> is null and <see cref="Reason"/> explains why when the
/// score is below the threshold or the top two candidates are too close (<c>ambiguous</c>).
/// </summary>
public sealed class CadMatchResult
{
    public string SourceName { get; set; } = "";
    public EquipmentModelDefinition? Model { get; set; }
    public string? ModelId { get; set; }
    /// <summary>Normalized score of the best candidate in <c>[0, 1]</c>.</summary>
    public double Score { get; set; }
    /// <summary>Confidence reported in the alignment UI (equals <see cref="Score"/>).</summary>
    public double Confidence { get; set; }
    /// <summary>Score gap between the best and second-best candidate.</summary>
    public double Margin { get; set; }
    public string Reason { get; set; } = CadMatchReasons.NoTokens;
    public IReadOnlyList<CadMatchCandidate> Candidates { get; set; } = Array.Empty<CadMatchCandidate>();
    public bool IsMatched => Model != null && !string.IsNullOrEmpty(ModelId);
}

/// <summary>
/// One equipment placeholder extracted from a CAD import: a DXF block INSERT (block name, layer,
/// insertion point, rotation, scale, attributes) or an IFC / STEP component node whose position is
/// derived from its metadata bounding box (centre X/Z, base Y, rotation 0).
/// </summary>
public sealed class CadPlacementCandidate
{
    public int Index { get; set; }
    /// <summary><c>dxf-block</c> for DXF INSERTs, <c>ifc-component</c> / <c>step-component</c> for model nodes.</summary>
    public string Kind { get; set; } = "dxf-block";
    public string NodeId { get; set; } = "";
    public string SourceId { get; set; } = "";
    public string SourceName { get; set; } = "";
    public string ClassName { get; set; } = "";
    public string Layer { get; set; } = "";
    public string? Handle { get; set; }
    public CadVec3 Position { get; set; } = new();
    public double RotationDeg { get; set; }
    public CadVec3 Scale { get; set; } = new(1, 1, 1);
    public Dictionary<string, string> Attributes { get; set; } = new();
    public bool IsBlock => Kind == "dxf-block";
}

/// <summary>User-confirmed choice for one candidate: candidate plus the selected library model id (null = unmatched).</summary>
public sealed record CadAlignmentSelection(CadPlacementCandidate Candidate, string? ModelId);

/// <summary>A candidate that was not converted into a station, with a stable reason code.</summary>
public sealed class CadAlignmentSkipped
{
    public int Index { get; set; }
    public string SourceName { get; set; } = "";
    /// <summary><c>unmatched</c>, <c>unknown_model</c> or <c>invalid_position</c>.</summary>
    public string Reason { get; set; } = "";
}

/// <summary>Outcome of aligning CAD placeholders: stations built (pure) or applied to the plant.</summary>
public sealed class CadAlignmentApplyResult
{
    public bool Applied { get; init; }
    public string? LineId { get; init; }
    public string? ZoneId { get; init; }
    public IReadOnlyList<string> AddedStationIds { get; init; } = Array.Empty<string>();
    public IReadOnlyList<CadAlignmentSkipped> Skipped { get; init; } = Array.Empty<CadAlignmentSkipped>();
    public string? FailureMessage { get; init; }
    public int AddedCount => AddedStationIds.Count;
    public int SkippedCount => Skipped.Count;
}

/// <summary>Result of building stations from alignment selections before they are added to a plant.</summary>
public sealed class CadAlignmentBuildResult
{
    public List<Plant.PlantStation> Stations { get; } = new();
    public List<CadAlignmentSkipped> Skipped { get; } = new();
}

/// <summary>Outcome of applying a CAD import to the plant (zone/line created, metadata recorded).</summary>
public sealed class CadImportApplyResult
{
    public string ZoneId { get; init; } = "";
    public string LineId { get; init; } = "";
    public bool PlantCreated { get; init; }
    public bool ZoneCreated { get; init; }
}
