using System;
using System.Collections.Generic;

namespace VirtualPathCore.Models.Cad;

/// <summary>Where a CAD import lands: always a new line, either in a brand new zone or in an existing zone.</summary>
public enum CadImportTargetKind
{
    NewZone,
    ExistingZone
}

/// <summary>Import destination chosen in the wizard (new zone, or an existing zone — e.g. the selected line's zone).</summary>
public sealed class CadImportTarget
{
    public CadImportTargetKind Kind { get; init; } = CadImportTargetKind.NewZone;
    public string? ZoneId { get; init; }

    public static CadImportTarget NewZone() => new() { Kind = CadImportTargetKind.NewZone };

    public static CadImportTarget ExistingZone(string zoneId) => new() { Kind = CadImportTargetKind.ExistingZone, ZoneId = zoneId ?? "" };
}

/// <summary>One selectable target in the import wizard ("New zone" or "Zone: &lt;name&gt;").</summary>
public sealed class CadImportTargetOption
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public CadImportTarget Target { get; init; } = CadImportTarget.NewZone();
    public string? ZoneId { get; init; }
    public bool IsNewZone => Target.Kind == CadImportTargetKind.NewZone;
    public override string ToString() => Label;
}

/// <summary>Validated import request passed to the CAD converter.</summary>
public sealed class CadImportRequest
{
    public string InputPath { get; init; } = "";
    public string Format { get; init; } = "auto";
    public double Deflection { get; init; } = 1.0;
    public CadImportTarget Target { get; init; } = CadImportTarget.NewZone();
    public string? Name { get; init; }
}

/// <summary>Resolved import plan: conversion arguments and the zone / line names that will be created.</summary>
public sealed class CadImportPlan
{
    public string InputPath { get; init; } = "";
    public string FileName { get; init; } = "";
    public string FileStem { get; init; } = "";
    public string DetectedFormat { get; init; } = "";
    public string Format { get; init; } = "auto";
    public double Deflection { get; init; } = 1.0;
    public CadImportTargetKind TargetKind { get; init; } = CadImportTargetKind.NewZone;
    public string? TargetZoneId { get; init; }
    public string ImportName { get; init; } = "";
    public string ZoneName { get; init; } = "";
    public string LineName { get; init; } = "";
}

/// <summary>User-facing summary of a successful conversion shown in the wizard's result card.</summary>
public sealed class CadImportSummary
{
    public string FileName { get; init; } = "";
    public string InputPath { get; init; } = "";
    public string Format { get; init; } = "";
    public double Deflection { get; init; }
    public int NodeCount { get; init; }
    public int LayerCount { get; init; }
    public int TriangleCount { get; init; }
    public int VertexCount { get; init; }
    public int PlaceholderCount { get; init; }
    public int WarningCount { get; init; }
    public CadVec3? BboxMin { get; init; }
    public CadVec3? BboxMax { get; init; }
    public string BboxSizeText { get; init; } = "";
    public string BboxText { get; init; } = "";
    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();
    public bool FromCache { get; init; }
    public string OutputDirectory { get; init; } = "";
    public string GlbPath { get; init; } = "";
    public string MetadataPath { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public bool HasPlaceholders => PlaceholderCount > 0;
}

/// <summary>Structured error shown in the wizard's error card (stable code + title + detail + remediation hint).</summary>
public sealed class CadImportError
{
    public string Code { get; init; } = "";
    public string Title { get; init; } = "";
    public string Message { get; init; } = "";
    public string Hint { get; init; } = "";
}
