using System;
using System.Collections.Generic;
using Silk.NET.Maths;
using VirtualPathCore.Graphics;
using VirtualPathCore.Graphics.Core;

namespace VirtualPathCore.Helpers;

/// <summary>
/// Small procedural mesh builder used by the industrial scene generator.
/// Every primitive is emitted with per-vertex normals and normalized to
/// counter-clockwise outward winding so back-face culling and lighting work.
/// </summary>
public sealed class MeshBuilder
{
    private readonly List<Vertex> _vertices = new();
    private readonly List<uint> _indices = new();
    private readonly Dictionary<(float X, float Y, float Z, float NX, float NY, float NZ), uint> _lookup = new();

    public int VertexCount => _vertices.Count;
    public int TriangleCount => _indices.Count / 3;

    public MeshData Build()
    {
        var vertices = _vertices.ToArray();
        MeshFactory.EnsureTangents(vertices);
        return new MeshData(vertices, _indices.ToArray());
    }

    /// <summary>Rigid transform: local rotation (degrees) followed by translation.</summary>
    public static Matrix4X4<float> Rigid(float x, float y, float z, float pitchDeg = 0f, float yawDeg = 0f, float rollDeg = 0f)
    {
        const float d2r = MathF.PI / 180f;
        var q = Quaternion<float>.CreateFromYawPitchRoll(yawDeg * d2r, pitchDeg * d2r, rollDeg * d2r);
        return Matrix4X4.CreateFromQuaternion(q) * Matrix4X4.CreateTranslation(new Vector3D<float>(x, y, z));
    }

    private static Vector3D<float> P(Vector3D<float> p, Matrix4X4<float>? xf)
        => xf.HasValue ? Vector3D.Transform(p, xf.Value) : p;

    private static Vector3D<float> N(Vector3D<float> n, Matrix4X4<float>? xf)
        => xf.HasValue ? Vector3D.Normalize(Vector3D.Transform(n, xf.Value)) : n;

    private static Vector3D<float> SafeNormalize(Vector3D<float> v)
    {
        float len2 = v.X * v.X + v.Y * v.Y + v.Z * v.Z;
        if (len2 < 1e-12f) return Vector3D<float>.UnitY;
        float inv = 1f / MathF.Sqrt(len2);
        return new Vector3D<float>(v.X * inv, v.Y * inv, v.Z * inv);
    }

    private void PushTri(Vector3D<float> a, Vector3D<float> b, Vector3D<float> c,
        Vector3D<float> na, Vector3D<float> nb, Vector3D<float> nc)
    {
        var e1 = b - a;
        var e2 = c - a;
        var cr = new Vector3D<float>(
            e1.Y * e2.Z - e1.Z * e2.Y,
            e1.Z * e2.X - e1.X * e2.Z,
            e1.X * e2.Y - e1.Y * e2.X);
        float crLen2 = cr.X * cr.X + cr.Y * cr.Y + cr.Z * cr.Z;
        if (crLen2 < 1e-16f) return;

        var hint = na + nb + nc;
        float dot = cr.X * hint.X + cr.Y * hint.Y + cr.Z * hint.Z;
        if (dot < 0f)
        {
            (b, c) = (c, b);
            (nb, nc) = (nc, nb);
        }

        _indices.Add(GetOrAddVertex(a, na));
        _indices.Add(GetOrAddVertex(b, nb));
        _indices.Add(GetOrAddVertex(c, nc));
    }

    private uint GetOrAddVertex(Vector3D<float> p, Vector3D<float> n)
    {
        var key = (p.X, p.Y, p.Z, n.X, n.Y, n.Z);
        if (_lookup.TryGetValue(key, out uint index))
            return index;
        index = (uint)_vertices.Count;
        _vertices.Add(new Vertex(p, n));
        _lookup[key] = index;
        return index;
    }

    public void AddTriangle(Vector3D<float> a, Vector3D<float> b, Vector3D<float> c,
        Vector3D<float> normal, Matrix4X4<float>? xf = null)
    {
        var nn = N(SafeNormalize(normal), xf);
        PushTri(P(a, xf), P(b, xf), P(c, xf), nn, nn, nn);
    }

    public void AddQuad(Vector3D<float> a, Vector3D<float> b, Vector3D<float> c, Vector3D<float> d,
        Vector3D<float> normal, Matrix4X4<float>? xf = null)
    {
        var nn = N(SafeNormalize(normal), xf);
        var pa = P(a, xf);
        var pb = P(b, xf);
        var pc = P(c, xf);
        var pd = P(d, xf);
        PushTri(pa, pb, pc, nn, nn, nn);
        PushTri(pa, pc, pd, nn, nn, nn);
    }

    public void AddQuadSmooth(Vector3D<float> a, Vector3D<float> b, Vector3D<float> c, Vector3D<float> d,
        Vector3D<float> na, Vector3D<float> nb, Vector3D<float> nc, Vector3D<float> nd,
        Matrix4X4<float>? xf = null)
    {
        var pa = P(a, xf);
        var pb = P(b, xf);
        var pc = P(c, xf);
        var pd = P(d, xf);
        var ma = N(SafeNormalize(na), xf);
        var mb = N(SafeNormalize(nb), xf);
        var mc = N(SafeNormalize(nc), xf);
        var md = N(SafeNormalize(nd), xf);
        PushTri(pa, pb, pc, ma, mb, mc);
        PushTri(pa, pc, pd, ma, mc, md);
    }

    // ---------- primitives ----------

    /// <summary>Axis-aligned box, optional 45-degree bevel on all edges and corners.</summary>
    public void AddBox(Vector3D<float> center, Vector3D<float> size, float bevel = 0f, Matrix4X4<float>? xf = null)
    {
        float hx = size.X * 0.5f, hy = size.Y * 0.5f, hz = size.Z * 0.5f;
        if (hx <= 0f || hy <= 0f || hz <= 0f) return;
        float b = Math.Clamp(bevel, 0f, MathF.Min(hx, MathF.Min(hy, hz)) * 0.48f);

        if (b < 1e-5f)
        {
            AddQuad(center + new Vector3D<float>(hx, -hy, -hz), center + new Vector3D<float>(hx, hy, -hz),
                center + new Vector3D<float>(hx, hy, hz), center + new Vector3D<float>(hx, -hy, hz), Vector3D<float>.UnitX, xf);
            AddQuad(center + new Vector3D<float>(-hx, -hy, -hz), center + new Vector3D<float>(-hx, hy, -hz),
                center + new Vector3D<float>(-hx, hy, hz), center + new Vector3D<float>(-hx, -hy, hz), -Vector3D<float>.UnitX, xf);
            AddQuad(center + new Vector3D<float>(-hx, hy, -hz), center + new Vector3D<float>(hx, hy, -hz),
                center + new Vector3D<float>(hx, hy, hz), center + new Vector3D<float>(-hx, hy, hz), Vector3D<float>.UnitY, xf);
            AddQuad(center + new Vector3D<float>(-hx, -hy, -hz), center + new Vector3D<float>(hx, -hy, -hz),
                center + new Vector3D<float>(hx, -hy, hz), center + new Vector3D<float>(-hx, -hy, hz), -Vector3D<float>.UnitY, xf);
            AddQuad(center + new Vector3D<float>(-hx, -hy, hz), center + new Vector3D<float>(hx, -hy, hz),
                center + new Vector3D<float>(hx, hy, hz), center + new Vector3D<float>(-hx, hy, hz), Vector3D<float>.UnitZ, xf);
            AddQuad(center + new Vector3D<float>(-hx, -hy, -hz), center + new Vector3D<float>(hx, -hy, -hz),
                center + new Vector3D<float>(hx, hy, -hz), center + new Vector3D<float>(-hx, hy, -hz), -Vector3D<float>.UnitZ, xf);
            return;
        }

        float ix = hx - b, iy = hy - b, iz = hz - b;

        // 6 inset faces
        for (int sx = -1; sx <= 1; sx += 2)
        {
            var n = new Vector3D<float>(sx, 0, 0);
            var c = center + new Vector3D<float>(sx * hx, 0, 0);
            AddQuad(c + new Vector3D<float>(0, -iy, -iz), c + new Vector3D<float>(0, iy, -iz),
                c + new Vector3D<float>(0, iy, iz), c + new Vector3D<float>(0, -iy, iz), n, xf);
        }
        for (int sy = -1; sy <= 1; sy += 2)
        {
            var n = new Vector3D<float>(0, sy, 0);
            var c = center + new Vector3D<float>(0, sy * hy, 0);
            AddQuad(c + new Vector3D<float>(-ix, 0, -iz), c + new Vector3D<float>(ix, 0, -iz),
                c + new Vector3D<float>(ix, 0, iz), c + new Vector3D<float>(-ix, 0, iz), n, xf);
        }
        for (int sz = -1; sz <= 1; sz += 2)
        {
            var n = new Vector3D<float>(0, 0, sz);
            var c = center + new Vector3D<float>(0, 0, sz * hz);
            AddQuad(c + new Vector3D<float>(-ix, -iy, 0), c + new Vector3D<float>(ix, -iy, 0),
                c + new Vector3D<float>(ix, iy, 0), c + new Vector3D<float>(-ix, iy, 0), n, xf);
        }

        // 12 edge bevels
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sy = -1; sy <= 1; sy += 2)
            {
                var n = SafeNormalize(new Vector3D<float>(sx, sy, 0));
                AddQuad(
                    center + new Vector3D<float>(sx * hx, sy * iy, -iz),
                    center + new Vector3D<float>(sx * hx, sy * iy, iz),
                    center + new Vector3D<float>(sx * ix, sy * hy, iz),
                    center + new Vector3D<float>(sx * ix, sy * hy, -iz), n, xf);
            }
            for (int sz = -1; sz <= 1; sz += 2)
            {
                var n = SafeNormalize(new Vector3D<float>(sx, 0, sz));
                AddQuad(
                    center + new Vector3D<float>(sx * hx, -iy, sz * iz),
                    center + new Vector3D<float>(sx * hx, iy, sz * iz),
                    center + new Vector3D<float>(sx * ix, iy, sz * hz),
                    center + new Vector3D<float>(sx * ix, -iy, sz * hz), n, xf);
            }
        }
        for (int sy = -1; sy <= 1; sy += 2)
        {
            for (int sz = -1; sz <= 1; sz += 2)
            {
                var n = SafeNormalize(new Vector3D<float>(0, sy, sz));
                AddQuad(
                    center + new Vector3D<float>(-ix, sy * hy, sz * iz),
                    center + new Vector3D<float>(ix, sy * hy, sz * iz),
                    center + new Vector3D<float>(ix, sy * iy, sz * hz),
                    center + new Vector3D<float>(-ix, sy * iy, sz * hz), n, xf);
            }
        }

        // 8 corner triangles
        for (int sx = -1; sx <= 1; sx += 2)
        {
            for (int sy = -1; sy <= 1; sy += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    var n = SafeNormalize(new Vector3D<float>(sx, sy, sz));
                    AddTriangle(
                        center + new Vector3D<float>(sx * hx, sy * iy, sz * iz),
                        center + new Vector3D<float>(sx * ix, sy * hy, sz * iz),
                        center + new Vector3D<float>(sx * ix, sy * iy, sz * hz), n, xf);
                }
            }
        }
    }

    /// <summary>Revolved profile around the local Y axis. Profile points are (radius, y).</summary>
    public void AddLathe(IReadOnlyList<(float R, float Y)> profile, int segments = 24, Matrix4X4<float>? xf = null)
    {
        if (profile == null || profile.Count < 2) return;
        for (int k = 0; k < profile.Count - 1; k++)
        {
            float r0 = profile[k].R, y0 = profile[k].Y, r1 = profile[k + 1].R, y1 = profile[k + 1].Y;
            if (r0 < 1e-5f && r1 < 1e-5f) continue;
            float dr = r1 - r0, dy = y1 - y0;
            float nl = MathF.Sqrt(dr * dr + dy * dy);
            if (nl < 1e-7f) continue;
            float nr = dy / nl, ny = -dr / nl;
            for (int i = 0; i < segments; i++)
            {
                float a0 = i * 2f * MathF.PI / segments;
                float a1 = (i + 1) * 2f * MathF.PI / segments;
                float c0 = MathF.Cos(a0), s0 = MathF.Sin(a0), c1 = MathF.Cos(a1), s1 = MathF.Sin(a1);
                var A = new Vector3D<float>(r0 * c0, y0, r0 * s0);
                var nA = new Vector3D<float>(nr * c0, ny, nr * s0);
                var B = new Vector3D<float>(r0 * c1, y0, r0 * s1);
                var nB = new Vector3D<float>(nr * c1, ny, nr * s1);
                var C = new Vector3D<float>(r1 * c1, y1, r1 * s1);
                var nC = new Vector3D<float>(nr * c1, ny, nr * s1);
                var D = new Vector3D<float>(r1 * c0, y1, r1 * s0);
                var nD = new Vector3D<float>(nr * c0, ny, nr * s0);
                AddQuadSmooth(A, B, C, D, nA, nB, nC, nD, xf);
            }
        }
    }

    /// <summary>Solid or chamfered cylinder centred at <paramref name="center"/>, axis along Y.</summary>
    public void AddCylinder(Vector3D<float> center, float radius, float height, int segments = 24, float bevel = 0f, Matrix4X4<float>? xf = null)
    {
        if (radius <= 0f || height <= 0f) return;
        float h = height * 0.5f;
        float b = Math.Clamp(bevel, 0f, MathF.Min(radius * 0.9f, h * 0.9f));
        var profile = new List<(float, float)>();
        if (b > 1e-5f)
        {
            profile.Add((0f, -h));
            profile.Add((radius - b, -h));
            profile.Add((radius, -h + b));
            profile.Add((radius, h - b));
            profile.Add((radius - b, h));
            profile.Add((0f, h));
        }
        else
        {
            profile.Add((0f, -h));
            profile.Add((radius, -h));
            profile.Add((radius, h));
            profile.Add((0f, h));
        }
        var m = Matrix4X4.CreateTranslation(center) * (xf ?? Matrix4X4<float>.Identity);
        AddLathe(profile, segments, m);
    }

    /// <summary>Hollow tube (pipe, bushing, ring) centred at <paramref name="center"/>, axis along Y.</summary>
    public void AddTube(Vector3D<float> center, float outerRadius, float innerRadius, float height, int segments = 24, Matrix4X4<float>? xf = null)
    {
        if (outerRadius <= 0f || height <= 0f) return;
        float ri = Math.Clamp(innerRadius, 0f, outerRadius * 0.95f);
        float h = height * 0.5f;
        var profile = new List<(float, float)>
        {
            (ri, -h), (outerRadius, -h), (outerRadius, h), (ri, h), (ri, -h)
        };
        var m = Matrix4X4.CreateTranslation(center) * (xf ?? Matrix4X4<float>.Identity);
        AddLathe(profile, segments, m);
    }

    public void AddSphere(Vector3D<float> center, float radius, int sectors = 18, int stacks = 12, Matrix4X4<float>? xf = null)
    {
        if (radius <= 0f) return;
        for (int i = 0; i < stacks; i++)
        {
            float lat0 = -MathF.PI * 0.5f + MathF.PI * i / stacks;
            float lat1 = -MathF.PI * 0.5f + MathF.PI * (i + 1) / stacks;
            float y0 = MathF.Sin(lat0), c0 = MathF.Cos(lat0);
            float y1 = MathF.Sin(lat1), c1 = MathF.Cos(lat1);
            for (int j = 0; j < sectors; j++)
            {
                float lon0 = 2f * MathF.PI * j / sectors;
                float lon1 = 2f * MathF.PI * (j + 1) / sectors;
                var n00 = new Vector3D<float>(c0 * MathF.Cos(lon0), y0, c0 * MathF.Sin(lon0));
                var n01 = new Vector3D<float>(c0 * MathF.Cos(lon1), y0, c0 * MathF.Sin(lon1));
                var n11 = new Vector3D<float>(c1 * MathF.Cos(lon1), y1, c1 * MathF.Sin(lon1));
                var n10 = new Vector3D<float>(c1 * MathF.Cos(lon0), y1, c1 * MathF.Sin(lon0));
                AddQuadSmooth(center + n00 * radius, center + n01 * radius, center + n11 * radius, center + n10 * radius,
                    n00, n01, n11, n10, xf);
            }
        }
    }

    /// <summary>Torus lying in the local XZ plane (hole along Y).</summary>
    public void AddTorus(Vector3D<float> center, float mainRadius, float tubeRadius, int majorSegments = 24, int minorSegments = 10, Matrix4X4<float>? xf = null)
    {
        if (mainRadius <= 0f || tubeRadius <= 0f) return;
        Vector3D<float> Pt(float u, float v)
        {
            float cu = MathF.Cos(u), su = MathF.Sin(u), cv = MathF.Cos(v), sv = MathF.Sin(v);
            return center + new Vector3D<float>((mainRadius + tubeRadius * cv) * cu, tubeRadius * sv, (mainRadius + tubeRadius * cv) * su);
        }
        Vector3D<float> Nt(float u, float v)
        {
            float cu = MathF.Cos(u), su = MathF.Sin(u), cv = MathF.Cos(v), sv = MathF.Sin(v);
            return new Vector3D<float>(cv * cu, sv, cv * su);
        }
        for (int i = 0; i < majorSegments; i++)
        {
            float u0 = 2f * MathF.PI * i / majorSegments;
            float u1 = 2f * MathF.PI * (i + 1) / majorSegments;
            for (int j = 0; j < minorSegments; j++)
            {
                float v0 = 2f * MathF.PI * j / minorSegments;
                float v1 = 2f * MathF.PI * (j + 1) / minorSegments;
                AddQuadSmooth(Pt(u0, v0), Pt(u1, v0), Pt(u1, v1), Pt(u0, v1),
                    Nt(u0, v0), Nt(u1, v0), Nt(u1, v1), Nt(u0, v1), xf);
            }
        }
    }

    /// <summary>Flat-sided prism (hex bolt heads, nuts) around Y.</summary>
    public void AddPrismY(Vector3D<float> center, int sides, float circumRadius, float height, float twistDeg = 0f, Matrix4X4<float>? xf = null)
    {
        if (sides < 3 || circumRadius <= 0f || height <= 0f) return;
        float h = height * 0.5f;
        float twist = twistDeg * MathF.PI / 180f;
        for (int i = 0; i < sides; i++)
        {
            float a0 = twist + 2f * MathF.PI * i / sides;
            float a1 = twist + 2f * MathF.PI * (i + 1) / sides;
            float am = (a0 + a1) * 0.5f;
            float x0 = MathF.Cos(a0) * circumRadius, z0 = MathF.Sin(a0) * circumRadius;
            float x1 = MathF.Cos(a1) * circumRadius, z1 = MathF.Sin(a1) * circumRadius;
            var p0 = center + new Vector3D<float>(x0, -h, z0);
            var p1 = center + new Vector3D<float>(x1, -h, z1);
            var p2 = center + new Vector3D<float>(x1, h, z1);
            var p3 = center + new Vector3D<float>(x0, h, z0);
            AddQuad(p0, p1, p2, p3, new Vector3D<float>(MathF.Cos(am), 0f, MathF.Sin(am)), xf);
            var top = center + new Vector3D<float>(0f, h, 0f);
            var bot = center + new Vector3D<float>(0f, -h, 0f);
            AddTriangle(top, p3, p2, Vector3D<float>.UnitY, xf);
            AddTriangle(bot, p0, p1, -Vector3D<float>.UnitY, xf);
        }
    }

    /// <summary>Beveled rectangular bar from <paramref name="a"/> to <paramref name="b"/> (Y is along the bar).</summary>
    public void AddBar(Vector3D<float> a, Vector3D<float> b, float width, float depth, float bevel = 0f)
    {
        var axis = b - a;
        float len = MathF.Sqrt(axis.X * axis.X + axis.Y * axis.Y + axis.Z * axis.Z);
        if (len < 1e-5f) return;
        var y = axis * (1f / len);
        var zHelper = MathF.Abs(y.Z) < 0.95f ? Vector3D<float>.UnitZ : Vector3D<float>.UnitX;
        var x = SafeNormalize(Vector3D.Cross(y, zHelper));
        var z = SafeNormalize(Vector3D.Cross(x, y));
        var mid = (a + b) * 0.5f;
        var m = new Matrix4X4<float>(
            x.X, x.Y, x.Z, 0f,
            y.X, y.Y, y.Z, 0f,
            z.X, z.Y, z.Z, 0f,
            mid.X, mid.Y, mid.Z, 1f);
        AddBox(Vector3D<float>.Zero, new Vector3D<float>(width, len, depth), bevel, m);
    }

    /// <summary>Smooth tube following a polyline (cables, hoses, conduits).</summary>
    public void AddTubePath(IReadOnlyList<Vector3D<float>> path, float radius, int sides = 8, bool caps = true, Matrix4X4<float>? xf = null)
    {
        if (path == null || path.Count < 2 || radius <= 0f) return;
        int n = path.Count;
        var tangents = new Vector3D<float>[n];
        for (int i = 0; i < n; i++)
        {
            Vector3D<float> t;
            if (i == 0) t = path[1] - path[0];
            else if (i == n - 1) t = path[n - 1] - path[n - 2];
            else t = path[i + 1] - path[i - 1];
            tangents[i] = SafeNormalize(t);
        }

        var normals = new Vector3D<float>[n];
        var binormals = new Vector3D<float>[n];
        for (int i = 0; i < n; i++)
        {
            var t = tangents[i];
            Vector3D<float> nn;
            if (i == 0)
            {
                var helper = MathF.Abs(t.Y) < 0.9f ? Vector3D<float>.UnitY : Vector3D<float>.UnitX;
                nn = SafeNormalize(Vector3D.Cross(t, helper));
            }
            else
            {
                nn = normals[i - 1] - t * (normals[i - 1].X * t.X + normals[i - 1].Y * t.Y + normals[i - 1].Z * t.Z);
                float len2 = nn.X * nn.X + nn.Y * nn.Y + nn.Z * nn.Z;
                nn = len2 < 1e-8f
                    ? SafeNormalize(Vector3D.Cross(t, MathF.Abs(t.Y) < 0.9f ? Vector3D<float>.UnitY : Vector3D<float>.UnitX))
                    : nn * (1f / MathF.Sqrt(len2));
            }
            normals[i] = nn;
            binormals[i] = SafeNormalize(Vector3D.Cross(t, nn));
        }

        var rings = new Vector3D<float>[n][];
        var ringNormals = new Vector3D<float>[n][];
        for (int i = 0; i < n; i++)
        {
            rings[i] = new Vector3D<float>[sides];
            ringNormals[i] = new Vector3D<float>[sides];
            for (int j = 0; j < sides; j++)
            {
                float a = 2f * MathF.PI * j / sides;
                var dir = normals[i] * MathF.Cos(a) + binormals[i] * MathF.Sin(a);
                rings[i][j] = path[i] + dir * radius;
                ringNormals[i][j] = dir;
            }
        }

        for (int i = 0; i < n - 1; i++)
        {
            for (int j = 0; j < sides; j++)
            {
                int j1 = (j + 1) % sides;
                AddQuadSmooth(rings[i][j], rings[i][j1], rings[i + 1][j1], rings[i + 1][j],
                    ringNormals[i][j], ringNormals[i][j1], ringNormals[i + 1][j1], ringNormals[i + 1][j], xf);
            }
        }

        if (caps)
        {
            var startCenter = path[0];
            var endCenter = path[n - 1];
            for (int j = 0; j < sides; j++)
            {
                int j1 = (j + 1) % sides;
                AddTriangle(startCenter, rings[0][j], rings[0][j1], -tangents[0], xf);
                AddTriangle(endCenter, rings[n - 1][j], rings[n - 1][j1], tangents[n - 1], xf);
            }
        }
    }
}
