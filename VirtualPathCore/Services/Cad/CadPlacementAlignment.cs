using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using VirtualPathCore.Models.Cad;
using VirtualPathCore.Models.Equipment;
using VirtualPathCore.Models.Plant;

namespace VirtualPathCore.Services.Cad;

/// <summary>
/// Extracts equipment placement placeholders from a <see cref="CadImportResult"/>:
/// DXF block INSERTs (block name, layer, position, rotation, attributes) and IFC / STEP component
/// nodes (name / class, position = centre of the metadata bounding box on the floor).
/// </summary>
public static class CadPlacementCandidates
{
    public const string DxfBlockKind = "dxf-block";
    public const string IfcComponentKind = "ifc-component";
    public const string StepComponentKind = "step-component";

    /// <summary>Number of placeholders that would be listed by the alignment step.</summary>
    public static int CountPlaceholders(CadImportResult result) => FromImportResult(result).Count;

    /// <summary>Placeholder candidates in document order (never null; empty when the model has none).</summary>
    public static IReadOnlyList<CadPlacementCandidate> FromImportResult(CadImportResult? result)
    {
        var list = new List<CadPlacementCandidate>();
        if (result == null) return list;

        string format = (result.Format ?? "").ToLowerInvariant();
        if (format == "dxf")
        {
            List<CadBlockPlaceholder> blocks = result.Metadata.BlockPlaceholders ?? new List<CadBlockPlaceholder>();
            if (blocks.Count > 0)
            {
                foreach (CadBlockPlaceholder block in blocks)
                {
                    if (block == null) continue;
                    list.Add(FromBlock(block, list.Count));
                }
                return list;
            }

            // Fallback for metadata without the flat list: placeholder nodes carrying an insert payload.
            foreach (CadNode node in result.EnumerateNodes())
            {
                if (!string.Equals(node.Kind, CadNodeKinds.Placeholder, StringComparison.OrdinalIgnoreCase) || node.Insert == null)
                    continue;
                var candidate = FromInsert(node.Insert, list.Count, node.Id);
                list.Add(candidate);
            }
            return list;
        }

        string kind = format == "ifc" ? IfcComponentKind : StepComponentKind;
        foreach (CadNode node in result.EnumerateNodes())
        {
            if (!string.Equals(node.Kind, CadNodeKinds.Component, StringComparison.OrdinalIgnoreCase))
                continue;
            if (node.BoundingBox == null || !node.BoundingBox.IsFinite)
                continue;
            CadBoundingBox bbox = node.BoundingBox;
            list.Add(new CadPlacementCandidate
            {
                Index = list.Count,
                Kind = kind,
                NodeId = node.Id,
                SourceId = node.SourceId ?? "",
                SourceName = string.IsNullOrWhiteSpace(node.Name) ? node.Id : node.Name,
                ClassName = node.ClassName ?? "",
                Layer = node.Layer ?? "",
                Position = new CadVec3(
                    (bbox.Min.X + bbox.Max.X) * 0.5,
                    bbox.Min.Y,
                    (bbox.Min.Z + bbox.Max.Z) * 0.5),
                RotationDeg = 0.0,
                Scale = new CadVec3(1, 1, 1)
            });
        }
        return list;
    }

    private static CadPlacementCandidate FromBlock(CadBlockPlaceholder block, int index)
    {
        var insert = new CadBlockInsert
        {
            BlockName = block.BlockName,
            Layer = block.Layer,
            Handle = block.Handle,
            Position = block.Position,
            RotationDeg = block.RotationDeg,
            Scale = block.Scale,
            Attributes = block.Attributes ?? new Dictionary<string, string>()
        };
        return FromInsert(insert, index, block.NodeId);
    }

    private static CadPlacementCandidate FromInsert(CadBlockInsert insert, int index, string? nodeId)
    {
        var attributes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (insert.Attributes != null)
        {
            foreach (KeyValuePair<string, string> pair in insert.Attributes)
            {
                if (pair.Key != null)
                    attributes[pair.Key] = pair.Value ?? "";
            }
        }
        return new CadPlacementCandidate
        {
            Index = index,
            Kind = DxfBlockKind,
            NodeId = nodeId ?? "",
            SourceId = insert.Handle ?? "",
            SourceName = insert.BlockName ?? "",
            ClassName = "",
            Layer = insert.Layer ?? "",
            Handle = insert.Handle,
            Position = insert.Position,
            RotationDeg = insert.RotationDeg,
            Scale = insert.Scale,
            Attributes = attributes
        };
    }
}

/// <summary>
/// Converts matched placeholder selections into <see cref="PlantStation"/> definitions. Pure: it does
/// not mutate a plant, so the caller can record one undo step when adding the stations to a line.
/// Position (mm, Y-up) and rotation Y (degrees) come straight from the CAD metadata; footprint,
/// clearance and height come from the matched equipment model definition.
/// </summary>
public static class CadAlignmentApplier
{
    public const string SkipUnmatched = "unmatched";
    public const string SkipUnknownModel = "unknown_model";
    public const string SkipInvalidPosition = "invalid_position";

    /// <summary>Create the station blueprint for one matched candidate (footprint / clearance from the model).</summary>
    public static PlantStation CreateStation(CadPlacementCandidate candidate, EquipmentModelDefinition model, string name)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(model);
        float rotY = double.IsFinite(candidate.RotationDeg) ? (float)candidate.RotationDeg : 0f;
        return new PlantStation
        {
            Id = "",
            Name = name,
            ModelId = model.Id,
            Transform = StationTransform.At(
                (float)candidate.Position.X,
                (float)candidate.Position.Y,
                (float)candidate.Position.Z,
                rotY,
                1f),
            Footprint = PlantStationPlacement.DefaultFootprint(model)
        };
    }

    /// <summary>
    /// Build stations for every selection whose <see cref="CadAlignmentSelection.ModelId"/> resolves in
    /// <paramref name="library"/>; unmatched / unknown / non-finite candidates are reported in
    /// <see cref="CadAlignmentBuildResult.Skipped"/>. Names are made unique against
    /// <paramref name="existingNames"/> and earlier stations in the batch. Ids stay empty so
    /// <c>PlantLayout.AddStation</c> assigns the next <c>st_N0</c>.
    /// </summary>
    public static CadAlignmentBuildResult BuildStations(
        IEnumerable<CadAlignmentSelection>? selections,
        EquipmentLibrary? library,
        IEnumerable<string>? existingNames = null)
    {
        var result = new CadAlignmentBuildResult();
        if (selections == null) return result;

        var usedNames = new HashSet<string>(
            (existingNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrWhiteSpace(n)),
            StringComparer.OrdinalIgnoreCase);

        foreach (CadAlignmentSelection? selection in selections)
        {
            if (selection?.Candidate == null) continue;
            CadPlacementCandidate candidate = selection.Candidate;

            if (string.IsNullOrWhiteSpace(selection.ModelId))
            {
                result.Skipped.Add(Skip(candidate, SkipUnmatched));
                continue;
            }

            EquipmentModelDefinition? model = library?.Find(selection.ModelId);
            if (model == null)
            {
                result.Skipped.Add(Skip(candidate, SkipUnknownModel));
                continue;
            }

            if (!double.IsFinite(candidate.Position.X) || !double.IsFinite(candidate.Position.Y) || !double.IsFinite(candidate.Position.Z))
            {
                result.Skipped.Add(Skip(candidate, SkipInvalidPosition));
                continue;
            }

            string baseName = !string.IsNullOrWhiteSpace(model.Name)
                ? model.Name
                : !string.IsNullOrWhiteSpace(candidate.SourceName)
                    ? candidate.SourceName
                    : string.IsNullOrWhiteSpace(model.BaseId) ? "Station" : model.BaseId;
            string name = UniqueName(usedNames, baseName.Trim());
            usedNames.Add(name);
            result.Stations.Add(CreateStation(candidate, model, name));
        }
        return result;
    }

    /// <summary>True when <paramref name="name"/> is already taken (case-insensitive); exposes the uniqueness rule for tests.</summary>
    public static string UniqueName(IEnumerable<string>? existingNames, string candidate)
    {
        var used = new HashSet<string>(
            (existingNames ?? Array.Empty<string>()).Where(n => !string.IsNullOrEmpty(n)),
            StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(candidate))
            return candidate;
        for (int i = 2; i < 100000; i++)
        {
            string next = candidate + " " + i.ToString(CultureInfo.InvariantCulture);
            if (!used.Contains(next))
                return next;
        }
        return candidate;
    }

    private static CadAlignmentSkipped Skip(CadPlacementCandidate candidate, string reason) => new()
    {
        Index = candidate.Index,
        SourceName = candidate.SourceName,
        Reason = reason
    };
}
