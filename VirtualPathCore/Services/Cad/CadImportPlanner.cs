using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using VirtualPathCore.Helpers;
using VirtualPathCore.Models;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// UI-free planning rules for the CAD import wizard: format detection from the file extension,
/// request validation, target resolution (new zone vs an existing zone such as the selected line's
/// zone), result summaries and structured error descriptions with remediation hints.
/// </summary>
public static class CadImportPlanner
{
    public const double MinDeflection = 0.0;
    public const double MaxDeflection = 1000.0;
    public const double DefaultDeflection = 1.0;

    /// <summary>Extensions offered by the import file picker (DXF / DWG / STEP / IFC).</summary>
    public static readonly string[] FilePickerPatterns = { "*.dxf", "*.dwg", "*.step", "*.stp", "*.ifc" };

    /// <summary>Formats the sidecar can convert.</summary>
    public static readonly string[] SupportedFormats = { "dxf", "step", "ifc" };

    /// <summary>Requested <c>--format</c> values accepted by the sidecar.</summary>
    public static readonly string[] RequestedFormats = { "auto", "dxf", "step", "ifc" };

    /// <summary>Resolve the source format from the file extension: <c>dxf</c>, <c>dwg</c>, <c>step</c>, <c>ifc</c> or <c>""</c>.</summary>
    public static string DetectFormat(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        string ext = Path.GetExtension(path.Trim()).ToLowerInvariant();
        return ext switch
        {
            ".dxf" => "dxf",
            ".dwg" => "dwg",
            ".step" or ".stp" => "step",
            ".ifc" => "ifc",
            _ => ""
        };
    }

    /// <summary>True when the extension is handled by the picker (DXF, DWG, STEP/STP, IFC). DWG is detected but rejected during planning.</summary>
    public static bool IsRecognizedExtension(string? path) => DetectFormat(path) is "dxf" or "dwg" or "step" or "ifc";

    /// <summary>Localized description of a detected format (used next to the file name in the wizard).</summary>
    public static string DescribeDetectedFormat(string? detectedFormat)
    {
        return (detectedFormat ?? "").ToLowerInvariant() switch
        {
            "dxf" => "DXF",
            "step" => "STEP",
            "ifc" => "IFC",
            "dwg" => LocalizationText.Get("CadFormatDwgUnsupportedLabel", "DWG (not supported — export as DXF first)"),
            _ => LocalizationText.Get("CadFormatUnknownLabel", "Unknown file type")
        };
    }

    /// <summary>Normalize a requested format: <c>auto</c>, <c>dxf</c>, <c>step</c> or <c>ifc</c>; null when invalid.</summary>
    public static string? NormalizeFormat(string? format)
    {
        string value = (format ?? "auto").Trim().ToLowerInvariant();
        return RequestedFormats.Contains(value, StringComparer.Ordinal) ? value : null;
    }

    /// <summary>Validate a deflection value: finite, greater than 0 and at most 1000 mm.</summary>
    public static bool IsValidDeflection(double deflection)
        => double.IsFinite(deflection) && deflection > MinDeflection && deflection <= MaxDeflection;

    /// <summary>Try to parse deflection text (invariant or current culture). Defaults to 1.0 when empty.</summary>
    public static bool TryParseDeflection(string? text, out double deflection)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            deflection = DefaultDeflection;
            return true;
        }
        string trimmed = text.Trim();
        if (!double.TryParse(trimmed, NumberStyles.Float, CultureInfo.InvariantCulture, out deflection)
            && !double.TryParse(trimmed, NumberStyles.Float, CultureInfo.CurrentCulture, out deflection))
        {
            deflection = 0.0;
            return false;
        }
        return IsValidDeflection(deflection);
    }

    /// <summary>Target choices for the wizard: "New zone" first, then every existing zone of the plant.</summary>
    public static IReadOnlyList<CadImportTargetOption> BuildTargetOptions(PlantLayout? plant, string? preferredZoneId = null)
    {
        var options = new List<CadImportTargetOption>
        {
            new()
            {
                Key = "new",
                Label = LocalizationText.Get("CadImportNewZone", "New zone"),
                Target = CadImportTarget.NewZone()
            }
        };
        if (plant?.Zones != null)
        {
            foreach (PlantZone zone in plant.Zones)
            {
                if (zone == null) continue;
                options.Add(new CadImportTargetOption
                {
                    Key = "zone:" + zone.Id,
                    Label = LocalizationText.Format("CadImportTargetZone", "Zone: {0}", string.IsNullOrWhiteSpace(zone.Name) ? zone.Id : zone.Name),
                    Target = CadImportTarget.ExistingZone(zone.Id),
                    ZoneId = zone.Id
                });
            }
        }
        return options;
    }

    /// <summary>Pick the option matching <paramref name="preferredZoneId"/> (e.g. the selected line's zone), or "New zone" when none matches.</summary>
    public static CadImportTargetOption SelectDefaultTarget(IReadOnlyList<CadImportTargetOption> options, string? preferredZoneId)
    {
        if (options == null || options.Count == 0)
            return new CadImportTargetOption { Key = "new", Label = LocalizationText.Get("CadImportNewZone", "New zone"), Target = CadImportTarget.NewZone() };
        if (!string.IsNullOrEmpty(preferredZoneId))
        {
            foreach (CadImportTargetOption option in options)
            {
                if (!option.IsNewZone && string.Equals(option.ZoneId, preferredZoneId, StringComparison.Ordinal))
                    return option;
            }
        }
        return options[0];
    }

    /// <summary>
    /// Validate <paramref name="request"/> against the current plant and resolve the zone / line names
    /// that applying the import will create. Issues use stable codes:
    /// <c>input_required</c>, <c>input_missing</c>, <c>input_unsupported</c>, <c>unsupported_format</c> (DWG),
    /// <c>format_invalid</c>, <c>deflection_invalid</c>, <c>zone_missing</c>, <c>name_too_long</c>.
    /// </summary>
    public static bool TryBuildPlan(CadImportRequest? request, PlantLayout? plant, out CadImportPlan plan, out IReadOnlyList<ValidationIssue> issues,
        bool requireExistingFile = true)
    {
        var list = new List<ValidationIssue>();
        issues = list;
        plan = new CadImportPlan();

        if (request == null)
        {
            list.Add(new ValidationIssue("input_required", "inputPath", LocalizationText.Get("CadErrInputRequired", "Select a CAD file to import.")));
            return false;
        }

        string inputPath = (request.InputPath ?? "").Trim();
        string detected = DetectFormat(inputPath);
        string fileName = "";
        string fileStem = "";
        string fullPath = inputPath;

        if (inputPath.Length == 0)
        {
            list.Add(new ValidationIssue("input_required", "inputPath", LocalizationText.Get("CadErrInputRequired", "Select a CAD file to import.")));
        }
        else
        {
            try
            {
                fullPath = Path.GetFullPath(inputPath);
                fileName = Path.GetFileName(fullPath);
                fileStem = Path.GetFileNameWithoutExtension(fullPath);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                list.Add(new ValidationIssue("input_missing", "inputPath", LocalizationText.Format("CadErrInputMissing", "The selected CAD file was not found: {0}", inputPath)));
                fullPath = inputPath;
            }

            if (detected == "dwg")
            {
                list.Add(new ValidationIssue("unsupported_format", "inputPath",
                    LocalizationText.Get("CadErrDwgUnsupported", "DWG files are not supported yet. Export the drawing as DXF (AutoCAD Save As, ODA File Converter or LibreDWG dwg2dxf) and import the DXF.")));
            }
            else if (detected.Length == 0)
            {
                string ext = Path.GetExtension(inputPath);
                list.Add(new ValidationIssue("input_unsupported", "inputPath",
                    LocalizationText.Format("CadErrExtensionUnsupported", "Unsupported CAD file type '{0}'. Supported: .dxf, .step, .stp, .ifc (DWG must be exported as DXF first).", string.IsNullOrEmpty(ext) ? "(none)" : ext)));
            }
            else if (requireExistingFile && !File.Exists(fullPath))
            {
                list.Add(new ValidationIssue("input_missing", "inputPath", LocalizationText.Format("CadErrInputMissing", "The selected CAD file was not found: {0}", fullPath)));
            }
        }

        string format = NormalizeFormat(request.Format) ?? "";
        if (format.Length == 0)
        {
            list.Add(new ValidationIssue("format_invalid", "format",
                LocalizationText.Format("CadErrFormatInvalid", "Unsupported format '{0}'. Choose auto, dxf, step or ifc.", request.Format ?? "")));
            format = "auto";
        }

        double deflection = request.Deflection;
        if (!IsValidDeflection(deflection))
        {
            list.Add(new ValidationIssue("deflection_invalid", "deflection",
                LocalizationText.Get("CadErrDeflectionInvalid", "Deflection must be a finite number greater than 0 and at most 1000 mm (default 1.0).")));
            deflection = DefaultDeflection;
        }

        string? name = request.Name?.Trim();
        if (!string.IsNullOrEmpty(name) && name.Length > 128)
        {
            list.Add(new ValidationIssue("name_too_long", "name",
                LocalizationText.Get("CadErrNameTooLong", "Import name must be at most 128 characters.")));
            name = name.Substring(0, 128);
        }

        string importName = !string.IsNullOrWhiteSpace(name)
            ? name!
            : !string.IsNullOrWhiteSpace(fileStem)
                ? fileStem
                : LocalizationText.Get("CadImportLineDefaultName", "CAD Import");

        CadImportTarget target = request.Target ?? CadImportTarget.NewZone();
        PlantZone? targetZone = null;
        if (target.Kind == CadImportTargetKind.ExistingZone)
        {
            targetZone = plant?.FindZone(target.ZoneId);
            if (targetZone == null)
            {
                list.Add(new ValidationIssue("zone_missing", "target",
                    LocalizationText.Format("CadErrZoneMissing", "The selected target zone '{0}' no longer exists in the plant. Choose another target.", target.ZoneId ?? "")));
            }
        }

        string zoneName = target.Kind == CadImportTargetKind.NewZone
            ? importName
            : targetZone?.Name ?? importName;
        string lineName = target.Kind == CadImportTargetKind.NewZone
            ? LocalizationText.Get("CadImportLineDefaultName", "CAD Import")
            : importName;

        plan = new CadImportPlan
        {
            InputPath = fullPath,
            FileName = fileName,
            FileStem = fileStem,
            DetectedFormat = detected,
            Format = format,
            Deflection = deflection,
            TargetKind = target.Kind,
            TargetZoneId = target.Kind == CadImportTargetKind.ExistingZone ? target.ZoneId : null,
            ImportName = importName,
            ZoneName = zoneName,
            LineName = lineName
        };
        return list.Count == 0;
    }

    /// <summary>Build a user-facing summary of a completed conversion (statistics, bbox, warnings, cache state).</summary>
    public static CadImportSummary Summarize(CadImportResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        CadMetadata metadata = result.Metadata;
        int nodes = metadata.Statistics.Nodes;
        if (nodes <= 0)
        {
            nodes = 0;
            foreach (CadNode _ in result.EnumerateNodes()) nodes++;
        }
        int layers = metadata.Layers?.Count ?? 0;
        if (layers <= 0) layers = metadata.Statistics.Layers;

        CadBoundingBox? bbox = metadata.BoundingBox;
        string sizeText = "";
        string bboxText = "";
        if (bbox != null && bbox.IsFinite)
        {
            CadVec3 size = bbox.Size;
            sizeText = LocalizationText.Format("CadSummaryBboxSize", "{0:0.#} × {1:0.#} × {2:0.#} mm", size.X, size.Y, size.Z);
            bboxText = LocalizationText.Format("CadSummaryBboxRange", "min ({0:0.#}, {1:0.#}, {2:0.#}) → max ({3:0.#}, {4:0.#}, {5:0.#}) mm",
                bbox.Min.X, bbox.Min.Y, bbox.Min.Z, bbox.Max.X, bbox.Max.Y, bbox.Max.Z);
        }

        List<string> warnings = (metadata.Warnings ?? new List<string>()).Where(w => !string.IsNullOrWhiteSpace(w)).ToList();
        return new CadImportSummary
        {
            FileName = string.IsNullOrWhiteSpace(metadata.Source.FileName) ? Path.GetFileName(result.InputPath ?? "") : metadata.Source.FileName,
            InputPath = result.InputPath ?? "",
            Format = metadata.Source.Format ?? "",
            Deflection = metadata.Deflection,
            NodeCount = nodes,
            LayerCount = layers,
            TriangleCount = metadata.Statistics.Triangles > 0 ? metadata.Statistics.Triangles : metadata.Glb?.TriangleCount ?? 0,
            VertexCount = metadata.Statistics.Vertices > 0 ? metadata.Statistics.Vertices : metadata.Glb?.VertexCount ?? 0,
            PlaceholderCount = CadPlacementCandidates.CountPlaceholders(result),
            WarningCount = warnings.Count,
            BboxMin = bbox?.Min,
            BboxMax = bbox?.Max,
            BboxSizeText = sizeText,
            BboxText = bboxText,
            Warnings = warnings,
            FromCache = result.FromCache,
            OutputDirectory = result.OutputDirectory ?? "",
            GlbPath = result.GlbPath ?? "",
            MetadataPath = result.MetadataPath ?? "",
            Sha256 = metadata.Source.Sha256 ?? ""
        };
    }

    /// <summary>
    /// Translate a conversion failure into a structured error card: stable code, localized title,
    /// technical detail and an actionable hint (missing sidecar, DWG → export as DXF, dependency
    /// missing, timeout, invalid output, missing input, invalid arguments, cancellation, …).
    /// </summary>
    public static CadImportError DescribeError(Exception exception, string? inputPath = null)
    {
        ArgumentNullException.ThrowIfNull(exception);
        bool isDwg = string.Equals(DetectFormat(inputPath), "dwg", StringComparison.Ordinal);

        switch (exception)
        {
            case CadSidecarNotFoundException sidecar:
                return new CadImportError
                {
                    Code = "sidecar_not_found",
                    Title = LocalizationText.Get("CadErrSidecarMissingTitle", "CAD converter not found"),
                    Message = sidecar.Message,
                    Hint = LocalizationText.Get("CadErrSidecarMissingHint", "Install the Python sidecar described in docs/cad-import.md (tools/cad-convert + its .venv) or set VP_CAD_CONVERT / VP_CAD_SIDECAR_DIR.")
                };

            case CadSidecarFailedException failed:
            {
                string code = string.IsNullOrWhiteSpace(failed.ErrorCode) ? "sidecar_failed" : failed.ErrorCode!;
                string message = !string.IsNullOrWhiteSpace(failed.ErrorLine) ? failed.ErrorLine! : failed.Message;
                string title;
                string hint;
                switch (code)
                {
                    case "unsupported_format":
                        title = LocalizationText.Get("CadErrUnsupportedFormatTitle", "Unsupported CAD format");
                        hint = !string.IsNullOrWhiteSpace(failed.Hint)
                            ? failed.Hint!
                            : isDwg || IsDwgMessage(message)
                                ? LocalizationText.Get("CadErrDwgHint", "Export the drawing as DXF first (AutoCAD Save As, ODA File Converter or LibreDWG dwg2dxf), then import the DXF.")
                                : LocalizationText.Get("CadErrUnsupportedFormatHint", "Export the drawing as DXF, STEP or IFC and try again.");
                        break;
                    case "dependency_missing":
                        title = LocalizationText.Get("CadErrDependencyMissingTitle", "CAD converter dependency missing");
                        hint = !string.IsNullOrWhiteSpace(failed.Hint)
                            ? failed.Hint!
                            : LocalizationText.Get("CadErrDependencyMissingHint", "Install the optional sidecar requirements (requirements-step.txt for STEP, requirements-ifc.txt for IFC) in tools/cad-convert/.venv.");
                        break;
                    default:
                        title = LocalizationText.Get("CadErrConversionFailedTitle", "CAD conversion failed");
                        hint = !string.IsNullOrWhiteSpace(failed.Hint)
                            ? failed.Hint!
                            : LocalizationText.Get("CadErrConversionFailedHint", "See docs/cad-import.md for supported formats and troubleshooting.");
                        break;
                }
                return new CadImportError { Code = code, Title = title, Message = message, Hint = hint };
            }

            case CadSidecarTimeoutException timeout:
                return new CadImportError
                {
                    Code = "sidecar_timeout",
                    Title = LocalizationText.Get("CadErrTimeoutTitle", "CAD conversion timed out"),
                    Message = timeout.Message,
                    Hint = LocalizationText.Get("CadErrTimeoutHint", "The converter was stopped and partial outputs were discarded. Simplify the drawing or raise CadSidecarOptions.Timeout and try again.")
                };

            case CadOutputInvalidException invalid:
                return new CadImportError
                {
                    Code = "invalid_output",
                    Title = LocalizationText.Get("CadErrInvalidOutputTitle", "Invalid CAD converter output"),
                    Message = invalid.Message,
                    Hint = LocalizationText.Get("CadErrInvalidOutputHint", "The converter did not produce a valid model.glb + metadata.json. Check the sidecar installation and its Python dependencies.")
                };

            case FileNotFoundException or DirectoryNotFoundException:
                return new CadImportError
                {
                    Code = "input_missing",
                    Title = LocalizationText.Get("CadErrInputMissingTitle", "CAD file not found"),
                    Message = exception.Message,
                    Hint = LocalizationText.Get("CadErrInputMissingHint", "Check that the file still exists and can be read.")
                };

            case ArgumentException or ArgumentOutOfRangeException:
                return new CadImportError
                {
                    Code = "invalid_arguments",
                    Title = LocalizationText.Get("CadErrInvalidArgumentsTitle", "Invalid import options"),
                    Message = exception.Message,
                    Hint = LocalizationText.Get("CadErrInvalidArgumentsHint", "Choose a supported format and a deflection between 0 and 1000 mm (default 1.0).")
                };

            case UnauthorizedAccessException or IOException:
                return new CadImportError
                {
                    Code = "io_error",
                    Title = LocalizationText.Get("CadErrIoTitle", "Could not read the CAD file"),
                    Message = exception.Message,
                    Hint = LocalizationText.Get("CadErrIoHint", "Check file permissions and try again.")
                };

            case OperationCanceledException:
                return new CadImportError
                {
                    Code = "cancelled",
                    Title = LocalizationText.Get("CadErrCancelledTitle", "CAD import cancelled"),
                    Message = exception.Message,
                    Hint = LocalizationText.Get("CadErrCancelledHint", "Nothing was imported.")
                };

            default:
                return new CadImportError
                {
                    Code = "conversion_failed",
                    Title = LocalizationText.Get("CadErrConversionFailedTitle", "CAD conversion failed"),
                    Message = exception.Message,
                    Hint = LocalizationText.Get("CadErrConversionFailedHint", "See docs/cad-import.md for supported formats and troubleshooting.")
                };
        }
    }

    private static bool IsDwgMessage(string? message)
        => !string.IsNullOrWhiteSpace(message) && message.IndexOf("DWG", StringComparison.OrdinalIgnoreCase) >= 0;
}
