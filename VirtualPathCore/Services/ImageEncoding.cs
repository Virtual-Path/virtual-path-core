using System;
using System.IO;

namespace VirtualPathCore.Services;

/// <summary>
/// Managed baseline JPEG encoder (4:4:4, 8-bit, quality 1-100) written in pure C#
/// so the CameraBridge MJPEG server and JPEG snapshots run on Windows, Linux and
/// macOS without System.Drawing.Common.
/// </summary>
public static class JpegEncoder
{
    private static readonly int[] ZigZag =
    {
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5,
        12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51,
        58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63
    };

    private static readonly byte[] StdLuminanceQuant =
    {
        16, 11, 10, 16, 24, 40, 51, 61,
        12, 12, 14, 19, 26, 58, 60, 55,
        14, 13, 16, 24, 40, 57, 69, 56,
        14, 17, 22, 29, 51, 87, 80, 62,
        18, 22, 37, 56, 68, 109, 103, 77,
        24, 35, 55, 64, 81, 104, 113, 92,
        49, 64, 78, 87, 103, 121, 120, 101,
        72, 92, 95, 98, 112, 100, 103, 99
    };

    private static readonly byte[] StdChrominanceQuant =
    {
        17, 18, 24, 47, 99, 99, 99, 99,
        18, 21, 26, 66, 99, 99, 99, 99,
        24, 26, 56, 99, 99, 99, 99, 99,
        47, 66, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99,
        99, 99, 99, 99, 99, 99, 99, 99
    };

    private static readonly byte[] DcLuminanceBits = { 0, 1, 5, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0, 0, 0 };
    private static readonly byte[] DcLuminanceValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };

    private static readonly byte[] DcChrominanceBits = { 0, 3, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 0, 0, 0, 0 };
    private static readonly byte[] DcChrominanceValues = { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 };

    private static readonly byte[] AcLuminanceBits = { 0, 2, 1, 3, 3, 2, 4, 3, 5, 5, 4, 4, 0, 0, 1, 0x7d };
    private static readonly byte[] AcLuminanceValues =
    {
        0x01, 0x02, 0x03, 0x00, 0x04, 0x11, 0x05, 0x12, 0x21, 0x31, 0x41, 0x06, 0x13, 0x51, 0x61, 0x07,
        0x22, 0x71, 0x14, 0x32, 0x81, 0x91, 0xa1, 0x08, 0x23, 0x42, 0xb1, 0xc1, 0x15, 0x52, 0xd1, 0xf0,
        0x24, 0x33, 0x62, 0x72, 0x82, 0x09, 0x0a, 0x16, 0x17, 0x18, 0x19, 0x1a, 0x25, 0x26, 0x27, 0x28,
        0x29, 0x2a, 0x34, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48, 0x49,
        0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68, 0x69,
        0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89,
        0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5, 0xa6, 0xa7,
        0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3, 0xc4, 0xc5,
        0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda, 0xe1, 0xe2,
        0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf1, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
        0xf9, 0xfa
    };

    private static readonly byte[] AcChrominanceBits = { 0, 2, 1, 2, 4, 4, 3, 4, 7, 5, 4, 4, 0, 1, 2, 0x77 };
    private static readonly byte[] AcChrominanceValues =
    {
        0x00, 0x01, 0x02, 0x03, 0x11, 0x04, 0x05, 0x21, 0x31, 0x06, 0x12, 0x41, 0x51, 0x07, 0x61, 0x71,
        0x13, 0x22, 0x32, 0x81, 0x08, 0x14, 0x42, 0x91, 0xa1, 0xb1, 0xc1, 0x09, 0x23, 0x33, 0x52, 0xf0,
        0x15, 0x62, 0x72, 0xd1, 0x0a, 0x16, 0x24, 0x34, 0xe1, 0x25, 0xf1, 0x17, 0x18, 0x19, 0x1a, 0x26,
        0x27, 0x28, 0x29, 0x2a, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x43, 0x44, 0x45, 0x46, 0x47, 0x48,
        0x49, 0x4a, 0x53, 0x54, 0x55, 0x56, 0x57, 0x58, 0x59, 0x5a, 0x63, 0x64, 0x65, 0x66, 0x67, 0x68,
        0x69, 0x6a, 0x73, 0x74, 0x75, 0x76, 0x77, 0x78, 0x79, 0x7a, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87,
        0x88, 0x89, 0x8a, 0x92, 0x93, 0x94, 0x95, 0x96, 0x97, 0x98, 0x99, 0x9a, 0xa2, 0xa3, 0xa4, 0xa5,
        0xa6, 0xa7, 0xa8, 0xa9, 0xaa, 0xb2, 0xb3, 0xb4, 0xb5, 0xb6, 0xb7, 0xb8, 0xb9, 0xba, 0xc2, 0xc3,
        0xc4, 0xc5, 0xc6, 0xc7, 0xc8, 0xc9, 0xca, 0xd2, 0xd3, 0xd4, 0xd5, 0xd6, 0xd7, 0xd8, 0xd9, 0xda,
        0xe2, 0xe3, 0xe4, 0xe5, 0xe6, 0xe7, 0xe8, 0xe9, 0xea, 0xf2, 0xf3, 0xf4, 0xf5, 0xf6, 0xf7, 0xf8,
        0xf9, 0xfa
    };

    private sealed class HuffmanTable
    {
        public readonly int[] Codes = new int[256];
        public readonly byte[] Sizes = new byte[256];

        public HuffmanTable(byte[] bits, byte[] values)
        {
            int code = 0, k = 0;
            for (int length = 1; length <= 16; length++)
            {
                for (int i = 0; i < bits[length - 1]; i++)
                {
                    int symbol = values[k++];
                    Codes[symbol] = code;
                    Sizes[symbol] = (byte)length;
                    code++;
                }
                code <<= 1;
            }
        }
    }

    private static readonly HuffmanTable DcLuminance = new(DcLuminanceBits, DcLuminanceValues);
    private static readonly HuffmanTable DcChrominance = new(DcChrominanceBits, DcChrominanceValues);
    private static readonly HuffmanTable AcLuminance = new(AcLuminanceBits, AcLuminanceValues);
    private static readonly HuffmanTable AcChrominance = new(AcChrominanceBits, AcChrominanceValues);

    private static readonly float[] CosTable = BuildCosTable();

    private static float[] BuildCosTable()
    {
        var table = new float[64];
        for (int x = 0; x < 8; x++)
            for (int u = 0; u < 8; u++)
                table[x * 8 + u] = MathF.Cos((2 * x + 1) * u * MathF.PI / 16f);
        return table;
    }

    private sealed class BitWriter
    {
        private readonly Stream _output;
        private int _accumulator;
        private int _bits;

        public BitWriter(Stream output) => _output = output;

        public void Write(int value, int length)
        {
            for (int i = length - 1; i >= 0; i--)
            {
                _accumulator = (_accumulator << 1) | ((value >> i) & 1);
                if (++_bits == 8)
                {
                    Emit(_accumulator & 0xFF);
                    _accumulator = 0;
                    _bits = 0;
                }
            }
        }

        private void Emit(int b)
        {
            _output.WriteByte((byte)b);
            if (b == 0xFF)
                _output.WriteByte(0); // byte stuffing
        }

        public void Flush()
        {
            if (_bits == 0) return;
            _accumulator <<= 8 - _bits;
            Emit(_accumulator & 0xFF);
            _accumulator = 0;
            _bits = 0;
        }
    }

    /// <summary>Encode top-down RGBA8 pixels as a baseline JPEG byte stream.</summary>
    public static byte[] Encode(byte[] rgba, int width, int height, int quality = 85)
    {
        if (rgba == null) throw new ArgumentNullException(nameof(rgba));
        if (width <= 0 || height <= 0) throw new ArgumentOutOfRangeException(nameof(width), "Image size must be positive.");
        if (rgba.Length < width * height * 4) throw new ArgumentException("RGBA buffer is smaller than width * height * 4.", nameof(rgba));
        quality = Math.Clamp(quality, 1, 100);

        byte[] lumQuant = ScaleQuantTable(StdLuminanceQuant, quality);
        byte[] chrQuant = ScaleQuantTable(StdChrominanceQuant, quality);

        // Colour conversion to full-resolution YCbCr planes (4:4:4 sampling).
        int pixels = width * height;
        var yPlane = new byte[pixels];
        var cbPlane = new byte[pixels];
        var crPlane = new byte[pixels];
        for (int i = 0, p = 0; i < pixels; i++, p += 4)
        {
            float r = rgba[p], g = rgba[p + 1], b = rgba[p + 2];
            yPlane[i] = ClampByte(0.299f * r + 0.587f * g + 0.114f * b);
            cbPlane[i] = ClampByte(-0.168736f * r - 0.331264f * g + 0.5f * b + 128f);
            crPlane[i] = ClampByte(0.5f * r - 0.418688f * g - 0.081312f * b + 128f);
        }

        using var output = new MemoryStream(pixels / 2 + 4096);

        // SOI
        output.WriteByte(0xFF); output.WriteByte(0xD8);

        // APP0 JFIF 1.1
        output.WriteByte(0xFF); output.WriteByte(0xE0);
        WriteUInt16(output, 16);
        output.Write(new byte[] { (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0 }, 0, 5);
        output.WriteByte(1); output.WriteByte(1); // version 1.1
        output.WriteByte(0); // units: aspect ratio
        WriteUInt16(output, 1); WriteUInt16(output, 1);
        output.WriteByte(0); output.WriteByte(0); // no thumbnail

        // DQT (tables are stored in zigzag order)
        WriteDqt(output, 0, lumQuant);
        WriteDqt(output, 1, chrQuant);

        // SOF0 baseline
        output.WriteByte(0xFF); output.WriteByte(0xC0);
        WriteUInt16(output, 8 + 3 * 3);
        output.WriteByte(8);
        WriteUInt16(output, (ushort)height);
        WriteUInt16(output, (ushort)width);
        output.WriteByte(3);
        output.WriteByte(1); output.WriteByte(0x11); output.WriteByte(0);
        output.WriteByte(2); output.WriteByte(0x11); output.WriteByte(1);
        output.WriteByte(3); output.WriteByte(0x11); output.WriteByte(1);

        // DHT
        WriteDht(output, 0x00, DcLuminanceBits, DcLuminanceValues);
        WriteDht(output, 0x10, AcLuminanceBits, AcLuminanceValues);
        WriteDht(output, 0x01, DcChrominanceBits, DcChrominanceValues);
        WriteDht(output, 0x11, AcChrominanceBits, AcChrominanceValues);

        // SOS
        output.WriteByte(0xFF); output.WriteByte(0xDA);
        WriteUInt16(output, 6 + 3 * 2);
        output.WriteByte(3);
        output.WriteByte(1); output.WriteByte(0x00);
        output.WriteByte(2); output.WriteByte(0x11);
        output.WriteByte(3); output.WriteByte(0x11);
        output.WriteByte(0); output.WriteByte(63); output.WriteByte(0);

        // Entropy-coded data
        var writer = new BitWriter(output);
        var block = new float[64];
        var dct = new float[64];
        var quantized = new int[64];
        int prevDcY = 0, prevDcCb = 0, prevDcCr = 0;
        byte[] lumQuantZigZag = ToZigZag(lumQuant);
        byte[] chrQuantZigZag = ToZigZag(chrQuant);

        for (int by = 0; by < height; by += 8)
        {
            for (int bx = 0; bx < width; bx += 8)
            {
                prevDcY = EncodeBlock(writer, yPlane, width, height, bx, by, block, dct, quantized, lumQuantZigZag, prevDcY, DcLuminance, AcLuminance);
                prevDcCb = EncodeBlock(writer, cbPlane, width, height, bx, by, block, dct, quantized, chrQuantZigZag, prevDcCb, DcChrominance, AcChrominance);
                prevDcCr = EncodeBlock(writer, crPlane, width, height, bx, by, block, dct, quantized, chrQuantZigZag, prevDcCr, DcChrominance, AcChrominance);
            }
        }
        writer.Flush();

        // EOI
        output.WriteByte(0xFF); output.WriteByte(0xD9);
        return output.ToArray();
    }

    private static int EncodeBlock(BitWriter writer, byte[] plane, int width, int height, int bx, int by,
        float[] block, float[] dct, int[] quantized, byte[] quantZigZag, int prevDc, HuffmanTable dc, HuffmanTable ac)
    {
        for (int y = 0; y < 8; y++)
        {
            int sy = Math.Min(by + y, height - 1);
            int row = sy * width;
            for (int x = 0; x < 8; x++)
            {
                int sx = Math.Min(bx + x, width - 1);
                block[y * 8 + x] = plane[row + sx] - 128f;
            }
        }

        ForwardDct(block, dct);

        for (int k = 0; k < 64; k++)
        {
            int natural = ZigZag[k];
            quantized[k] = (int)MathF.Round(dct[natural] / quantZigZag[k]);
        }

        // DC coefficient (differential)
        int dcValue = quantized[0];
        int diff = dcValue - prevDc;
        int dcCat = BitLength(diff);
        writer.Write(dc.Codes[dcCat], dc.Sizes[dcCat]);
        if (dcCat > 0)
            writer.Write(diff < 0 ? diff + (1 << dcCat) - 1 : diff, dcCat);

        // AC coefficients (run-length + Huffman)
        int zeroRun = 0;
        for (int k = 1; k < 64; k++)
        {
            int value = quantized[k];
            if (value == 0)
            {
                zeroRun++;
                continue;
            }
            while (zeroRun >= 16)
            {
                writer.Write(ac.Codes[0xF0], ac.Sizes[0xF0]); // ZRL
                zeroRun -= 16;
            }
            int cat = BitLength(value);
            int symbol = (zeroRun << 4) | cat;
            writer.Write(ac.Codes[symbol], ac.Sizes[symbol]);
            writer.Write(value < 0 ? value + (1 << cat) - 1 : value, cat);
            zeroRun = 0;
        }
        if (zeroRun > 0)
            writer.Write(ac.Codes[0x00], ac.Sizes[0x00]); // EOB

        return dcValue;
    }

    private static int BitLength(int value)
    {
        if (value < 0) value = -value;
        int bits = 0;
        while (value > 0)
        {
            bits++;
            value >>= 1;
        }
        return bits;
    }

    private static void ForwardDct(float[] input, float[] output)
    {
        Span<float> temp = stackalloc float[64];
        const float invSqrt2 = 0.70710678f;

        // Rows
        for (int y = 0; y < 8; y++)
        {
            int row = y * 8;
            for (int u = 0; u < 8; u++)
            {
                float sum = 0f;
                for (int x = 0; x < 8; x++)
                    sum += input[row + x] * CosTable[x * 8 + u];
                temp[row + u] = sum * (u == 0 ? invSqrt2 : 1f) * 0.5f;
            }
        }

        // Columns
        for (int u = 0; u < 8; u++)
        {
            for (int v = 0; v < 8; v++)
            {
                float sum = 0f;
                for (int y = 0; y < 8; y++)
                    sum += temp[y * 8 + u] * CosTable[y * 8 + v];
                output[v * 8 + u] = sum * (v == 0 ? invSqrt2 : 1f) * 0.5f;
            }
        }
    }

    private static byte[] ScaleQuantTable(byte[] standard, int quality)
    {
        int scale = quality < 50 ? 5000 / quality : 200 - quality * 2;
        var table = new byte[64];
        for (int i = 0; i < 64; i++)
        {
            int value = (standard[i] * scale + 50) / 100;
            table[i] = (byte)Math.Clamp(value, 1, 255);
        }
        return table;
    }

    private static byte[] ToZigZag(byte[] natural)
    {
        var zigzag = new byte[64];
        for (int k = 0; k < 64; k++)
            zigzag[k] = natural[ZigZag[k]];
        return zigzag;
    }

    private static byte ClampByte(float value)
    {
        int v = (int)(value + 0.5f);
        return (byte)(v < 0 ? 0 : v > 255 ? 255 : v);
    }

    private static void WriteUInt16(Stream stream, int value)
    {
        stream.WriteByte((byte)(value >> 8));
        stream.WriteByte((byte)(value & 0xFF));
    }

    private static void WriteDqt(Stream stream, int tableId, byte[] quantZigZag)
    {
        stream.WriteByte(0xFF); stream.WriteByte(0xDB);
        WriteUInt16(stream, 67);
        stream.WriteByte((byte)tableId); // 8-bit precision, table id
        stream.Write(quantZigZag, 0, 64);
    }

    private static void WriteDht(Stream stream, int classAndId, byte[] bits, byte[] values)
    {
        stream.WriteByte(0xFF); stream.WriteByte(0xC4);
        WriteUInt16(stream, 2 + 1 + 16 + values.Length);
        stream.WriteByte((byte)classAndId);
        stream.Write(bits, 0, 16);
        stream.Write(values, 0, values.Length);
    }
}
