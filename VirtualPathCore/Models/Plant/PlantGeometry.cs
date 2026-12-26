using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace VirtualPathCore.Models.Plant;

/// <summary>A point in the floor plane (X right, Z forward), millimetres.</summary>
public readonly record struct GeometryPoint2(double X, double Z);

/// <summary>
/// Oriented bounding box (rectangle) of one station footprint in the X/Z plane: centred on the station
/// position, sized <c>width × depth</c> before rotation and rotated by <c>rotY</c> degrees around +Y.
/// Uses the exact same axis convention, SAT overlap and edge-to-edge distance as the
/// <c>virtual-path-sim</c> <c>ScenarioValidator</c> layout rules (so the editor check matches sim).
/// </summary>
public sealed class OrientedFootprint
{
    public double CenterX { get; }
    public double CenterZ { get; }
    public double HalfWidth { get; }
    public double HalfDepth { get; }
    public double RotationDeg { get; }
    public double Clearance { get; }

    /// <summary>Unit local +X axis in the (X, Z) plane: (cos r, sin r).</summary>
    public GeometryPoint2 AxisX { get; }
    /// <summary>Unit local +Z axis in the (X, Z) plane: (-sin r, cos r).</summary>
    public GeometryPoint2 AxisZ { get; }

    public double Width => HalfWidth * 2.0;
    public double Depth => HalfDepth * 2.0;

    public OrientedFootprint(double centerX, double centerZ, double width, double depth, double rotationDeg, double clearance = 0.0)
    {
        if (!double.IsFinite(centerX) || !double.IsFinite(centerZ))
            throw new ArgumentException("OBB centre must be finite.");
        if (!(width > 0.0) || !(depth > 0.0) || !double.IsFinite(width) || !double.IsFinite(depth))
            throw new ArgumentException("OBB width and depth must be positive finite numbers.");
        if (!double.IsFinite(rotationDeg))
            throw new ArgumentException("OBB rotation must be finite.");

        CenterX = centerX;
        CenterZ = centerZ;
        HalfWidth = width / 2.0;
        HalfDepth = depth / 2.0;
        RotationDeg = rotationDeg;
        Clearance = double.IsFinite(clearance) && clearance > 0.0 ? clearance : 0.0;
        double radians = rotationDeg * Math.PI / 180.0;
        double cos = Math.Cos(radians);
        double sin = Math.Sin(radians);
        AxisX = new GeometryPoint2(cos, sin);
        AxisZ = new GeometryPoint2(-sin, cos);
    }

    /// <summary>Four corners in the X/Z plane, counter-clockwise: (+w,+d), (-w,+d), (-w,-d), (+w,-d).</summary>
    public GeometryPoint2[] Corners()
    {
        double[] signsU = { 1.0, -1.0, -1.0, 1.0 };
        double[] signsV = { 1.0, 1.0, -1.0, -1.0 };
        var corners = new GeometryPoint2[4];
        for (int i = 0; i < 4; i++)
        {
            double alongU = signsU[i] * HalfWidth;
            double alongV = signsV[i] * HalfDepth;
            corners[i] = new GeometryPoint2(
                CenterX + alongU * AxisX.X + alongV * AxisZ.X,
                CenterZ + alongU * AxisX.Z + alongV * AxisZ.Z);
        }
        return corners;
    }

    /// <summary>Axis-aligned bounds of the rotated rectangle in the X/Z plane.</summary>
    public (double MinX, double MinZ, double MaxX, double MaxZ) Aabb()
    {
        GeometryPoint2[] corners = Corners();
        double minX = corners[0].X, maxX = corners[0].X, minZ = corners[0].Z, maxZ = corners[0].Z;
        for (int i = 1; i < corners.Length; i++)
        {
            minX = Math.Min(minX, corners[i].X);
            maxX = Math.Max(maxX, corners[i].X);
            minZ = Math.Min(minZ, corners[i].Z);
            maxZ = Math.Max(maxZ, corners[i].Z);
        }
        return (minX, minZ, maxX, maxZ);
    }
}

/// <summary>Stable rule codes shared with <c>virtual-path-sim</c> Scenario v1 validation.</summary>
public static class PlantGeometryRuleCodes
{
    public const string FootprintOverlap = "LAYOUT_FOOTPRINT_OVERLAP";
    public const string ClearanceViolation = "LAYOUT_CLEARANCE_VIOLATION";
    public const string AisleWidthBelowMin = "AISLE_WIDTH_BELOW_MIN";
}

/// <summary>One layout geometry violation mirroring the sim validation-result shape.</summary>
public sealed class PlantGeometryViolation
{
    public string Code { get; set; } = "";
    public string Severity { get; set; } = "error";
    public List<string> EntityIds { get; set; } = new();
    public string Message { get; set; } = "";
    public string? FixHint { get; set; }

    /// <summary>Measured edge-to-edge gap for clearance violations (mm).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? GapMm { get; set; }

    /// <summary>Required gap / minimum width for clearance and aisle violations (mm).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? RequiredMm { get; set; }
}

/// <summary>Pairwise geometry result for two stations (in declaration order).</summary>
public sealed class PlantGeometryPairResult
{
    public string StationA { get; set; } = "";
    public string StationB { get; set; } = "";
    public bool Overlaps { get; set; }
    /// <summary>Edge-to-edge distance in millimetres; 0 when the footprints overlap or touch.</summary>
    public double EdgeGapMm { get; set; }
    /// <summary><c>max(clearanceA, clearanceB)</c> in millimetres (sim clearance semantics).</summary>
    public double RequiredClearanceMm { get; set; }
    public bool ClearanceSatisfied { get; set; }
}

/// <summary>Aisle width check result (Scenario v1 aisles carry width/minWidth but no geometry).</summary>
public sealed class PlantGeometryAisleResult
{
    public string Id { get; set; } = "";
    public string? Name { get; set; }
    public double WidthMm { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? MinWidthMm { get; set; }
    public bool Satisfied { get; set; }
}

/// <summary>Exported geometry of one station (millimetres, Y-up).</summary>
public sealed class StationGeometryExport
{
    public string StationId { get; set; } = "";
    public string Name { get; set; } = "";
    public string ModelId { get; set; } = "";
    public string ZoneId { get; set; } = "";
    public string LineId { get; set; } = "";

    /// <summary>Station origin <c>[x, y, z]</c> (mm).</summary>
    public double[] Position { get; set; } = Array.Empty<double>();
    public double RotationYDeg { get; set; }
    /// <summary>Footprint <c>[width, depth]</c> before rotation (mm).</summary>
    public double[] FootprintSize { get; set; } = Array.Empty<double>();
    public double Clearance { get; set; }
    /// <summary>Envelope height used for the 3D AABB (model height or 1800 mm fallback).</summary>
    public double Height { get; set; }

    /// <summary>OBB corners as <c>[[x, z], ...]</c> in counter-clockwise order.</summary>
    public double[][] Corners { get; set; } = Array.Empty<double[]>();
    /// <summary>Footprint AABB: <c>[minX, minZ, maxX, maxZ]</c>.</summary>
    public double[] FootprintAabb { get; set; } = Array.Empty<double>();
    /// <summary>3D AABB: <c>[minX, minY, minZ]</c>.</summary>
    public double[] AabbMin { get; set; } = Array.Empty<double>();
    /// <summary>3D AABB: <c>[maxX, maxY, maxZ]</c>.</summary>
    public double[] AabbMax { get; set; } = Array.Empty<double>();
}

/// <summary>Full geometry export of a plant: per-station OBB/AABB, pairwise checks and violations.</summary>
public sealed class PlantGeometryExport
{
    public string SchemaVersion { get; set; } = "1.0";
    public string Units { get; set; } = "mm";
    public string UpAxis { get; set; } = "Y";
    public string PlantId { get; set; } = "";
    public string PlantName { get; set; } = "";
    public List<StationGeometryExport> Stations { get; set; } = new();
    public List<PlantGeometryPairResult> Pairs { get; set; } = new();
    public List<PlantGeometryAisleResult> Aisles { get; set; } = new();
    public List<PlantGeometryViolation> Violations { get; set; } = new();
}

/// <summary>3D axis-aligned bounding box of one station (millimetres, Y-up).</summary>
public sealed class StationBoundingBox
{
    public string StationId { get; set; } = "";
    public double[] Min { get; set; } = Array.Empty<double>();
    public double[] Max { get; set; } = Array.Empty<double>();
    public double[] Size { get; set; } = Array.Empty<double>();
}
