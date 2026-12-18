using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Silk.NET.Maths;

namespace VirtualPathCore.Services;

/// <summary>One captured viewport frame: normalized depth buffer + camera metadata.</summary>
public sealed record CameraCapture(int Width, int Height, float[] NormalizedDepth, float Near, float Far, string IntrinsicsJson, byte[]? Rgba = null);

/// <summary>Converts OpenGL normalized depth buffers to millimetre depth and JSON intrinsics.</summary>
public static class DepthSnapshot
{
    public static ushort[] ToMillimetres(float[] normalizedDepth, int width, int height, float near, float far)
    {
        if (normalizedDepth.Length != width * height)
            throw new ArgumentException("Depth buffer length mismatch.");
        var result = new ushort[width * height];
        double n = near;
        double f = far;
        for (int i = 0; i < normalizedDepth.Length; i++)
        {
            float d = normalizedDepth[i];
            if (!(d > 0f) || d >= 0.99999f)
            {
                result[i] = 0;
                continue;
            }
            double zNdc = 2.0 * d - 1.0;
            double zEye = 2.0 * n * f / (f + n - zNdc * (f - n));
            double mm = zEye * 1000.0;
            result[i] = mm >= 1.0 && mm <= 65535.0 ? (ushort)Math.Round(mm) : (ushort)0;
        }
        return result;
    }

    public static string BuildIntrinsicsJson(int width, int height, float fovDegrees,
        Vector3D<float> position, Vector3D<float> front, Vector3D<float> right, Vector3D<float> up,
        float near, float far)
    {
        double fovRad = fovDegrees * Math.PI / 180.0;
        double fy = height / (2.0 * Math.Tan(fovRad / 2.0));
        double fx = fy;
        double cx = width * 0.5;
        double cy = height * 0.5;
        var payload = new
        {
            width,
            height,
            fx,
            fy,
            cx,
            cy,
            near,
            far,
            depthUnit = "mm",
            depthScale = 1.0,
            camera = new
            {
                position = new[] { position.X, position.Y, position.Z },
                front = new[] { front.X, front.Y, front.Z },
                right = new[] { right.X, right.Y, right.Z },
                up = new[] { up.X, up.Y, up.Z }
            }
        };
        return JsonSerializer.Serialize(payload);
    }
}

/// <summary>Minimal 16-bit greyscale PNG encoder (no external dependencies).</summary>
public static class Png16Writer
{
    private static readonly byte[] Signature = { 137, 80, 78, 71, 13, 10, 26, 10 };

    public static byte[] EncodeGray16(ushort[] pixels, int width, int height)
    {
        if (pixels.Length != width * height)
            throw new ArgumentException("Pixel buffer length mismatch.");
        using var ms = new MemoryStream();
        ms.Write(Signature, 0, Signature.Length);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 16;
        ihdr[9] = 0;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);

        int stride = width * 2;
        var raw = new byte[height * (1 + stride)];
        int pos = 0;
        for (int y = 0; y < height; y++)
        {
            raw[pos++] = 0;
            int row = y * width;
            for (int x = 0; x < width; x++)
            {
                ushort v = pixels[row + x];
                raw[pos++] = (byte)(v >> 8);
                raw[pos++] = (byte)(v & 0xFF);
            }
        }
        using var zms = new MemoryStream();
        using (var zlib = new ZLibStream(zms, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);
        WriteChunk(ms, "IDAT", zms.ToArray());
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    public static byte[] EncodeRgb(byte[] rgba, int width, int height)
    {
        if (rgba.Length != width * height * 4)
            throw new ArgumentException("RGBA buffer length mismatch.");
        using var ms = new MemoryStream();
        ms.Write(Signature, 0, Signature.Length);

        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(0, 4), (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4, 4), (uint)height);
        ihdr[8] = 8;
        ihdr[9] = 2;
        WriteChunk(ms, "IHDR", ihdr);

        int stride = width * 3;
        var raw = new byte[height * (1 + stride)];
        int pos = 0;
        for (int y = 0; y < height; y++)
        {
            raw[pos++] = 0;
            int row = y * width * 4;
            for (int x = 0; x < width; x++)
            {
                int src = row + x * 4;
                raw[pos++] = rgba[src];
                raw[pos++] = rgba[src + 1];
                raw[pos++] = rgba[src + 2];
            }
        }
        using var zms = new MemoryStream();
        using (var zlib = new ZLibStream(zms, CompressionLevel.Fastest, leaveOpen: true))
            zlib.Write(raw, 0, raw.Length);
        WriteChunk(ms, "IDAT", zms.ToArray());
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        var lenBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)data.Length);
        stream.Write(lenBytes, 0, 4);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes, 0, 4);
        stream.Write(data, 0, data.Length);
        var crcInput = new byte[4 + data.Length];
        Buffer.BlockCopy(typeBytes, 0, crcInput, 0, 4);
        Buffer.BlockCopy(data, 0, crcInput, 4, data.Length);
        uint crc = Crc32(crcInput);
        var crcBytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes, 0, 4);
    }

    private static uint Crc32(byte[] data)
    {
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return crc ^ 0xFFFFFFFFu;
    }
}
