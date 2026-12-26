using System;
using System.Collections.Generic;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>
/// Footprint of one plant station in scene metres (X = width, Z = depth, Y = up), used by
/// <see cref="PlantSpatialIndex"/> for picking / hover / fit-view queries.
/// </summary>
public sealed record PlantSpatialEntry(
    string StationId,
    Vector3D<float> Center,
    float HalfWidth,
    float HalfDepth,
    float RotationYDegrees,
    float BaseY,
    float Height,
    string ModelId = "",
    string ZoneId = "",
    string LineId = "",
    string Name = "",
    float ClearanceHalfWidth = 0f,
    float ClearanceHalfDepth = 0f)
{
    /// <summary>Half extents of the axis-aligned bounding box around the rotated footprint (XZ).</summary>
    public (float X, float Z) AabbHalfExtents()
    {
        float yaw = RotationYDegrees * (MathF.PI / 180f);
        float c = MathF.Abs(MathF.Cos(yaw)), s = MathF.Abs(MathF.Sin(yaw));
        return (c * HalfWidth + s * HalfDepth, s * HalfWidth + c * HalfDepth);
    }

    /// <summary>Same as <see cref="AabbHalfExtents"/> including the clearance pad extents.</summary>
    public (float X, float Z) ClearanceAabbHalfExtents()
    {
        float yaw = RotationYDegrees * (MathF.PI / 180f);
        float c = MathF.Abs(MathF.Cos(yaw)), s = MathF.Abs(MathF.Sin(yaw));
        return (c * (HalfWidth + ClearanceHalfWidth) + s * (HalfDepth + ClearanceHalfDepth),
                s * (HalfWidth + ClearanceHalfWidth) + c * (HalfDepth + ClearanceHalfDepth));
    }
}

/// <summary>Result of a <see cref="PlantSpatialIndex.TryRaycastNearest"/> query.</summary>
public readonly record struct PlantSpatialRayHit(PlantSpatialEntry Entry, float Distance, Vector3D<float> Point);

/// <summary>
/// Lightweight uniform-grid spatial index over station footprints on the floor plane (X/Z), in scene metres.
/// Speeds up station picking / hover (<see cref="PointInStation"/>, <see cref="QueryRadius"/>,
/// <see cref="RaycastNearest"/>) and fit-view bounds (<see cref="Bounds"/>) for plants with hundreds of stations
/// without touching any scene objects. Oriented footprints are tested exactly; the grid only provides broad-phase
/// candidate pruning. All queries are deterministic (ties broken by station id).
/// </summary>
public sealed class PlantSpatialIndex
{
    public const float DefaultCellSize = 4f;
    private const float Epsilon = 1e-4f;

    private readonly PlantSpatialEntry[] _entries;
    private readonly float[] _cos;
    private readonly float[] _sin;
    private readonly float[] _aabbHalfX;
    private readonly float[] _aabbHalfZ;
    private readonly Dictionary<long, List<int>> _cells = new();
    private readonly int[] _marks;
    private int _stamp;

    private readonly float _minX, _minZ, _maxX, _maxZ;
    private readonly int _maxCellX, _maxCellZ;
    private readonly float _cellSize;

    public PlantSpatialIndex(IEnumerable<PlantSpatialEntry> entries, float cellSize = DefaultCellSize)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _cellSize = cellSize > 0.01f && float.IsFinite(cellSize) ? cellSize : DefaultCellSize;

        _entries = new List<PlantSpatialEntry>(entries).ToArray();
        int n = _entries.Length;
        _cos = new float[n];
        _sin = new float[n];
        _aabbHalfX = new float[n];
        _aabbHalfZ = new float[n];
        _marks = new int[n];

        if (n == 0)
        {
            _bounds = new Bounds3(Vector3D<float>.Zero, Vector3D<float>.Zero);
            return;
        }

        float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
        float bMinX = float.MaxValue, bMinZ = float.MaxValue, bMaxX = float.MinValue, bMaxZ = float.MinValue;
        float minY = float.MaxValue, maxY = float.MinValue;

        for (int i = 0; i < n; i++)
        {
            var e = _entries[i];
            float yaw = e.RotationYDegrees * (MathF.PI / 180f);
            float c = MathF.Cos(yaw), s = MathF.Sin(yaw);
            _cos[i] = c;
            _sin[i] = s;
            float hw = MathF.Max(0f, e.HalfWidth), hd = MathF.Max(0f, e.HalfDepth);
            float phw = hw + MathF.Max(0f, e.ClearanceHalfWidth), phd = hd + MathF.Max(0f, e.ClearanceHalfDepth);
            float bx = MathF.Abs(c) * phw + MathF.Abs(s) * phd;
            float bz = MathF.Abs(s) * phw + MathF.Abs(c) * phd;
            // The grid covers the clearance-expanded footprint so padding queries are never pruned by the broad phase.
            _aabbHalfX[i] = bx;
            _aabbHalfZ[i] = bz;

            minX = MathF.Min(minX, e.Center.X - bx);
            maxX = MathF.Max(maxX, e.Center.X + bx);
            minZ = MathF.Min(minZ, e.Center.Z - bz);
            maxZ = MathF.Max(maxZ, e.Center.Z + bz);

            bMinX = MathF.Min(bMinX, e.Center.X - bx);
            bMaxX = MathF.Max(bMaxX, e.Center.X + bx);
            bMinZ = MathF.Min(bMinZ, e.Center.Z - bz);
            bMaxZ = MathF.Max(bMaxZ, e.Center.Z + bz);
            minY = MathF.Min(minY, e.BaseY);
            maxY = MathF.Max(maxY, e.BaseY + MathF.Max(0f, e.Height));
        }

        _minX = minX;
        _minZ = minZ;
        _maxX = maxX + Epsilon;
        _maxZ = maxZ + Epsilon;
        _maxCellX = Math.Max(0, (int)MathF.Floor((_maxX - _minX) / _cellSize));
        _maxCellZ = Math.Max(0, (int)MathF.Floor((_maxZ - _minZ) / _cellSize));
        _bounds = new Bounds3(new Vector3D<float>(bMinX, minY, bMinZ), new Vector3D<float>(bMaxX, maxY, bMaxZ));

        // Register each footprint in every grid cell its AABB overlaps (broad phase).
        for (int i = 0; i < n; i++)
        {
            var e = _entries[i];
            int cx0 = CellX(e.Center.X - _aabbHalfX[i] - Epsilon);
            int cx1 = CellX(e.Center.X + _aabbHalfX[i] + Epsilon);
            int cz0 = CellZ(e.Center.Z - _aabbHalfZ[i] - Epsilon);
            int cz1 = CellZ(e.Center.Z + _aabbHalfZ[i] + Epsilon);
            for (int cx = cx0; cx <= cx1; cx++)
            for (int cz = cz0; cz <= cz1; cz++)
            {
                long key = CellKey(cx, cz);
                if (!_cells.TryGetValue(key, out var list))
                {
                    list = new List<int>(2);
                    _cells[key] = list;
                }
                list.Add(i);
            }
        }
    }

    /// <summary>Entries in declaration order.</summary>
    public IReadOnlyList<PlantSpatialEntry> Entries => _entries;

    public int Count => _entries.Length;

    /// <summary>Number of non-empty grid cells.</summary>
    public int CellCount => _cells.Count;

    public float CellSize => _cellSize;

    /// <summary>World-space bounds of every station footprint (including clearance pads and heights) for fit-view.</summary>
    public Bounds3 Bounds => _bounds;

    private readonly Bounds3 _bounds;

    /// <summary>Build an index from plant stations using the same specs as the 3D visuals (via <see cref="PlantSceneBuilder"/>).</summary>
    public static PlantSpatialIndex FromPlant(Models.Plant.PlantLayout? plant, EquipmentLibrary? library = null, float cellSize = DefaultCellSize)
        => FromSpecs(PlantSceneBuilder.BuildSpecs(plant, library), cellSize);

    /// <summary>Build an index from generated scene specs (station bodies + clearance pads).</summary>
    public static PlantSpatialIndex FromSpecs(IEnumerable<PlantSceneObjectSpec>? specs, float cellSize = DefaultCellSize)
    {
        var entries = new List<PlantSpatialEntry>();
        if (specs == null) return new PlantSpatialIndex(entries, cellSize);

        var list = new List<PlantSceneObjectSpec>(specs);
        var pads = new Dictionary<string, PlantSceneObjectSpec>(StringComparer.Ordinal);
        foreach (var spec in list)
        {
            if (spec.Kind == PlantSceneSpecKind.ClearancePad)
                pads[spec.StationId] = spec;
        }

        foreach (var spec in list)
        {
            if (spec.Kind != PlantSceneSpecKind.StationBody) continue;
            float halfW = MathF.Max(0f, spec.Size.X * 0.5f);
            float halfD = MathF.Max(0f, spec.Size.Z * 0.5f);
            float baseY = spec.Position.Y - spec.Size.Y * 0.5f;
            float clearW = 0f, clearD = 0f;
            if (pads.TryGetValue(spec.StationId, out var pad))
            {
                clearW = MathF.Max(0f, pad.Size.X * 0.5f - halfW);
                clearD = MathF.Max(0f, pad.Size.Z * 0.5f - halfD);
            }
            entries.Add(new PlantSpatialEntry(
                StationId: spec.StationId,
                Center: new Vector3D<float>(spec.Position.X, baseY, spec.Position.Z),
                HalfWidth: halfW,
                HalfDepth: halfD,
                RotationYDegrees: spec.RotationYDegrees,
                BaseY: baseY,
                Height: MathF.Max(0f, spec.Size.Y),
                ModelId: spec.ModelId,
                ZoneId: spec.ZoneId,
                LineId: spec.LineId,
                Name: spec.Name,
                ClearanceHalfWidth: clearW,
                ClearanceHalfDepth: clearD));
        }
        return new PlantSpatialIndex(entries, cellSize);
    }

    // ---------- grid helpers ----------

    private static long CellKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

    private int CellX(float x) => Math.Clamp((int)MathF.Floor((x - _minX) / _cellSize), 0, _maxCellX);

    private int CellZ(float z) => Math.Clamp((int)MathF.Floor((z - _minZ) / _cellSize), 0, _maxCellZ);

    private void ForEachCandidate(float minX, float minZ, float maxX, float maxZ, Action<int> visit)
    {
        if (_entries.Length == 0) return;
        if (maxX < _minX || minX > _maxX || maxZ < _minZ || minZ > _maxZ) return;

        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_marks);
            _stamp = 1;
        }
        int stamp = _stamp;

        int cx0 = CellX(minX), cx1 = CellX(maxX);
        int cz0 = CellZ(minZ), cz1 = CellZ(maxZ);
        for (int cx = cx0; cx <= cx1; cx++)
        for (int cz = cz0; cz <= cz1; cz++)
        {
            if (!_cells.TryGetValue(CellKey(cx, cz), out var bucket)) continue;
            for (int k = 0; k < bucket.Count; k++)
            {
                int idx = bucket[k];
                if (_marks[idx] == stamp) continue;
                _marks[idx] = stamp;
                visit(idx);
            }
        }
    }

    private static float ClampHalf(float value) => MathF.Max(0f, value);

    private float DistanceToFootprintXZ(int idx, float x, float z, bool includeClearance)
    {
        var e = _entries[idx];
        float dx = x - e.Center.X, dz = z - e.Center.Z;
        float c = _cos[idx], s = _sin[idx];
        float lx = dx * c - dz * s;
        float lz = dx * s + dz * c;
        float hw = ClampHalf(e.HalfWidth) + (includeClearance ? ClampHalf(e.ClearanceHalfWidth) : 0f);
        float hd = ClampHalf(e.HalfDepth) + (includeClearance ? ClampHalf(e.ClearanceHalfDepth) : 0f);
        float ox = MathF.Max(MathF.Abs(lx) - hw, 0f);
        float oz = MathF.Max(MathF.Abs(lz) - hd, 0f);
        return MathF.Sqrt(ox * ox + oz * oz);
    }

    private bool ContainsLocal(int idx, float x, float z, bool includeClearance)
    {
        var e = _entries[idx];
        float dx = x - e.Center.X, dz = z - e.Center.Z;
        float c = _cos[idx], s = _sin[idx];
        float lx = dx * c - dz * s;
        float lz = dx * s + dz * c;
        float hw = ClampHalf(e.HalfWidth) + (includeClearance ? ClampHalf(e.ClearanceHalfWidth) : 0f);
        float hd = ClampHalf(e.HalfDepth) + (includeClearance ? ClampHalf(e.ClearanceHalfDepth) : 0f);
        return MathF.Abs(lx) <= hw + Epsilon && MathF.Abs(lz) <= hd + Epsilon;
    }

    // ---------- queries ----------

    /// <summary>
    /// Stations whose footprint (optionally including the clearance pad) is within <paramref name="radius"/> of
    /// <paramref name="center"/> on the X/Z plane. Sorted by distance, then station id.
    /// </summary>
    public IReadOnlyList<PlantSpatialEntry> QueryRadius(Vector3D<float> center, float radius, bool includeClearance = false)
    {
        var result = new List<PlantSpatialEntry>();
        if (_entries.Length == 0 || radius < 0f || !float.IsFinite(radius)) return result;

        var hits = new List<(float Distance, int Index)>();
        ForEachCandidate(center.X - radius, center.Z - radius, center.X + radius, center.Z + radius, idx =>
        {
            float d = DistanceToFootprintXZ(idx, center.X, center.Z, includeClearance);
            if (d <= radius + Epsilon) hits.Add((d, idx));
        });
        hits.Sort((a, b) =>
        {
            int byDistance = a.Distance.CompareTo(b.Distance);
            return byDistance != 0 ? byDistance : string.CompareOrdinal(_entries[a.Index].StationId, _entries[b.Index].StationId);
        });
        foreach (var hit in hits) result.Add(_entries[hit.Index]);
        return result;
    }

    /// <summary>
    /// Stations whose footprint (optionally including the clearance pad) intersects the axis-aligned X/Z box
    /// <paramref name="min"/>..<paramref name="max"/> (Y is ignored). Sorted by station id.
    /// </summary>
    public IReadOnlyList<PlantSpatialEntry> QueryBox(Vector3D<float> min, Vector3D<float> max, bool includeClearance = false)
    {
        var result = new List<PlantSpatialEntry>();
        if (_entries.Length == 0) return result;

        float minX = MathF.Min(min.X, max.X), maxX = MathF.Max(min.X, max.X);
        float minZ = MathF.Min(min.Z, max.Z), maxZ = MathF.Max(min.Z, max.Z);
        float bcx = (minX + maxX) * 0.5f, bcz = (minZ + maxZ) * 0.5f;
        float bex = (maxX - minX) * 0.5f, bez = (maxZ - minZ) * 0.5f;

        var indices = new List<int>();
        ForEachCandidate(minX, minZ, maxX, maxZ, idx =>
        {
            if (BoxIntersectsFootprint(idx, bcx, bcz, bex, bez, includeClearance)) indices.Add(idx);
        });
        indices.Sort((a, b) => string.CompareOrdinal(_entries[a].StationId, _entries[b].StationId));
        foreach (int idx in indices) result.Add(_entries[idx]);
        return result;
    }

    private bool BoxIntersectsFootprint(int idx, float bcx, float bcz, float bex, float bez, bool includeClearance)
    {
        var e = _entries[idx];
        float c = _cos[idx], s = _sin[idx];
        float ac = MathF.Abs(c), asin = MathF.Abs(s);
        float hw = ClampHalf(e.HalfWidth) + (includeClearance ? ClampHalf(e.ClearanceHalfWidth) : 0f);
        float hd = ClampHalf(e.HalfDepth) + (includeClearance ? ClampHalf(e.ClearanceHalfDepth) : 0f);
        float dx = e.Center.X - bcx, dz = e.Center.Z - bcz;

        // Axis (1, 0).
        if (MathF.Abs(dx) > bex + hw * ac + hd * asin + Epsilon) return false;
        // Axis (0, 1).
        if (MathF.Abs(dz) > bez + hw * asin + hd * ac + Epsilon) return false;
        // Footprint local X axis (c, -s).
        if (MathF.Abs(dx * c - dz * s) > hw + bex * ac + bez * asin + Epsilon) return false;
        // Footprint local Z axis (s, c).
        if (MathF.Abs(dx * s + dz * c) > hd + bex * asin + bez * ac + Epsilon) return false;
        return true;
    }

    /// <summary>Station whose footprint (optionally including the clearance pad) contains <paramref name="point"/> (X/Z).</summary>
    public PlantSpatialEntry? PointInStation(Vector3D<float> point, bool includeClearance = false)
    {
        if (_entries.Length == 0) return null;
        int best = -1;
        float bestDist2 = float.MaxValue;
        ForEachCandidate(point.X, point.Z, point.X, point.Z, idx =>
        {
            if (!ContainsLocal(idx, point.X, point.Z, includeClearance)) return;
            float dx = _entries[idx].Center.X - point.X, dz = _entries[idx].Center.Z - point.Z;
            float d2 = dx * dx + dz * dz;
            // Squared distances within 1e-4 (0.01 m) count as a tie → deterministic ordinal id order.
            if (best < 0 || d2 < bestDist2 - 1e-4f ||
                (MathF.Abs(d2 - bestDist2) <= 1e-4f && string.CompareOrdinal(_entries[idx].StationId, _entries[best].StationId) < 0))
            {
                best = idx;
                bestDist2 = d2;
            }
        });
        return best >= 0 ? _entries[best] : null;
    }

    /// <summary>Nearest station footprint hit by a ray, or null. Direction is normalised internally.</summary>
    public PlantSpatialEntry? RaycastNearest(Vector3D<float> origin, Vector3D<float> direction, out float distance,
        float maxDistance = float.PositiveInfinity, bool includeClearance = false)
    {
        if (TryRaycastNearest(origin, direction, out var hit, maxDistance, includeClearance))
        {
            distance = hit.Distance;
            return hit.Entry;
        }
        distance = 0f;
        return null;
    }

    /// <summary>
    /// Nearest station footprint (optionally including the clearance pad) hit by a ray on the X/Z plane.
    /// Vertical rays test the footprint under the ray origin at distance 0.
    /// </summary>
    public bool TryRaycastNearest(Vector3D<float> origin, Vector3D<float> direction, out PlantSpatialRayHit hit,
        float maxDistance = float.PositiveInfinity, bool includeClearance = false)
    {
        hit = default;
        if (_entries.Length == 0) return false;

        float len = MathF.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (len < 1e-8f || !float.IsFinite(len)) return false;
        float limit = float.IsNaN(maxDistance) || maxDistance < 0f ? 0f : maxDistance;
        float dx = direction.X / len, dy = direction.Y / len, dz = direction.Z / len;

        // Vertical ray: only the footprint under the origin can be hit (t = 0).
        if (MathF.Abs(dx) < 1e-6f && MathF.Abs(dz) < 1e-6f)
        {
            var vertical = PointInStation(origin, includeClearance);
            if (vertical == null) return false;
            hit = new PlantSpatialRayHit(vertical, 0f, origin);
            return true;
        }

        // Clip the X/Z ray to the index bounds (and maxDistance).
        float tEnter = 0f, tExit = limit;
        if (!ClipAxis(origin.X, dx, _minX, _maxX, ref tEnter, ref tExit)) return false;
        if (!ClipAxis(origin.Z, dz, _minZ, _maxZ, ref tEnter, ref tExit)) return false;
        if (tEnter > tExit + Epsilon) return false;

        if (++_stamp == int.MaxValue)
        {
            Array.Clear(_marks);
            _stamp = 1;
        }
        int stamp = _stamp;

        float startT = MathF.Max(0f, tEnter);
        float px = origin.X + dx * startT;
        float pz = origin.Z + dz * startT;
        int cellX = CellX(px), cellZ = CellZ(pz);
        int stepX = dx > 0f ? 1 : dx < 0f ? -1 : 0;
        int stepZ = dz > 0f ? 1 : dz < 0f ? -1 : 0;
        float tDeltaX = stepX != 0 ? _cellSize / MathF.Abs(dx) : float.PositiveInfinity;
        float tDeltaZ = stepZ != 0 ? _cellSize / MathF.Abs(dz) : float.PositiveInfinity;

        float nextBoundaryX = _minX + (cellX + (stepX > 0 ? 1 : 0)) * _cellSize;
        float nextBoundaryZ = _minZ + (cellZ + (stepZ > 0 ? 1 : 0)) * _cellSize;
        float tMaxX = stepX != 0 ? startT + (nextBoundaryX - px) / dx : float.PositiveInfinity;
        float tMaxZ = stepZ != 0 ? startT + (nextBoundaryZ - pz) / dz : float.PositiveInfinity;

        int bestIdx = -1;
        float bestT = float.PositiveInfinity;

        void TestCell(int cx, int cz)
        {
            if (!_cells.TryGetValue(CellKey(cx, cz), out var bucket)) return;
            for (int k = 0; k < bucket.Count; k++)
            {
                int idx = bucket[k];
                if (_marks[idx] == stamp) continue;
                _marks[idx] = stamp;
                if (!RayHitsEntry(idx, origin, dx, dz, MathF.Min(tExit, limit), includeClearance, out float t)) continue;
                if (t < bestT - 1e-5f ||
                    (MathF.Abs(t - bestT) <= 1e-5f && bestIdx >= 0 && string.CompareOrdinal(_entries[idx].StationId, _entries[bestIdx].StationId) < 0))
                {
                    bestT = t;
                    bestIdx = idx;
                }
            }
        }

        // 2D grid traversal (Amanatides & Woo) over cells crossed by the X/Z ray.
        float endT = MathF.Min(tExit, limit);
        int guard = _maxCellX + _maxCellZ + 4;
        while (guard-- > 0)
        {
            TestCell(cellX, cellZ);
            if (bestIdx >= 0 && bestT <= MathF.Min(tMaxX, tMaxZ) + 1e-5f)
                break; // any later cell starts beyond the best hit found so far

            if (tMaxX <= tMaxZ)
            {
                if (tMaxX > endT + Epsilon || stepX == 0) break;
                cellX += stepX;
                if (cellX < 0 || cellX > _maxCellX) break;
                tMaxX += tDeltaX;
            }
            else
            {
                if (tMaxZ > endT + Epsilon || stepZ == 0) break;
                cellZ += stepZ;
                if (cellZ < 0 || cellZ > _maxCellZ) break;
                tMaxZ += tDeltaZ;
            }
        }

        if (bestIdx < 0) return false;
        var entry = _entries[bestIdx];
        hit = new PlantSpatialRayHit(entry, bestT,
            new Vector3D<float>(origin.X + dx * bestT, origin.Y + dy * bestT, origin.Z + dz * bestT));
        return true;
    }

    private static bool ClipAxis(float origin, float dir, float min, float max, ref float tEnter, ref float tExit)
    {
        if (MathF.Abs(dir) < 1e-9f)
            return origin >= min - Epsilon && origin <= max + Epsilon;
        float inv = 1f / dir;
        float t1 = (min - origin) * inv, t2 = (max - origin) * inv;
        if (t1 > t2) (t1, t2) = (t2, t1);
        tEnter = MathF.Max(tEnter, t1);
        tExit = MathF.Min(tExit, t2);
        return tEnter <= tExit + Epsilon;
    }

    private bool RayHitsEntry(int idx, Vector3D<float> origin, float dx, float dz, float maxDistance,
        bool includeClearance, out float distance)
    {
        distance = 0f;
        var e = _entries[idx];
        float c = _cos[idx], s = _sin[idx];
        float ox = origin.X - e.Center.X, oz = origin.Z - e.Center.Z;
        float lox = ox * c - oz * s;
        float loz = ox * s + oz * c;
        float ldx = dx * c - dz * s;
        float ldz = dx * s + dz * c;
        float hw = ClampHalf(e.HalfWidth) + (includeClearance ? ClampHalf(e.ClearanceHalfWidth) : 0f);
        float hd = ClampHalf(e.HalfDepth) + (includeClearance ? ClampHalf(e.ClearanceHalfDepth) : 0f);

        float tMin = 0f, tMax = maxDistance;
        if (!Slab(lox, ldx, -hw, hw, ref tMin, ref tMax)) return false;
        if (!Slab(loz, ldz, -hd, hd, ref tMin, ref tMax)) return false;
        if (tMin > tMax + Epsilon) return false;
        distance = MathF.Max(0f, tMin);
        return true;
    }

    private static bool Slab(float origin, float dir, float min, float max, ref float tMin, ref float tMax)
    {
        if (MathF.Abs(dir) < 1e-8f)
            return origin >= min - Epsilon && origin <= max + Epsilon;
        float inv = 1f / dir;
        float t1 = (min - origin) * inv, t2 = (max - origin) * inv;
        if (t1 > t2) (t1, t2) = (t2, t1);
        tMin = MathF.Max(tMin, t1);
        tMax = MathF.Min(tMax, t2);
        return tMin <= tMax + Epsilon;
    }
}
