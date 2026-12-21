using StbImageSharp;
using VirtualPathCore.Services;

namespace VirtualPathCore.Tests;

public class ImageEncodingTests
{
    private static byte[] SolidRgba(int width, int height, byte r, byte g, byte b)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < rgba.Length; i += 4)
        {
            rgba[i] = r;
            rgba[i + 1] = g;
            rgba[i + 2] = b;
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    [Fact]
    public void JpegEncoder_WritesJfifBaselineStreamForSolidColour()
    {
        const int width = 64, height = 48;
        byte[] rgba = SolidRgba(width, height, 220, 40, 30);

        byte[] jpeg = JpegEncoder.Encode(rgba, width, height, quality: 90);

        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);
        Assert.Equal(0xFF, jpeg[^2]);
        Assert.Equal(0xD9, jpeg[^1]);

        var decoded = ImageResult.FromMemory(jpeg, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        int p = (height / 2 * width + width / 2) * 4;
        Assert.InRange(decoded.Data[p], 190, 255);
        Assert.InRange(decoded.Data[p + 1], 10, 80);
        Assert.InRange(decoded.Data[p + 2], 5, 70);
        Assert.Equal(255, decoded.Data[p + 3]);
    }

    [Fact]
    public void JpegEncoder_PreservesTwoColourRegions()
    {
        const int width = 80, height = 40;
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int p = (y * width + x) * 4;
                bool left = x < width / 2;
                rgba[p] = left ? (byte)20 : (byte)240;
                rgba[p + 1] = left ? (byte)40 : (byte)230;
                rgba[p + 2] = left ? (byte)230 : (byte)30;
                rgba[p + 3] = 255;
            }
        }

        byte[] jpeg = JpegEncoder.Encode(rgba, width, height, quality: 95);
        var decoded = ImageResult.FromMemory(jpeg, ColorComponents.RedGreenBlueAlpha);

        int lp = (height / 2 * width + width / 4) * 4;
        int rp = (height / 2 * width + width * 3 / 4) * 4;
        Assert.True(decoded.Data[lp + 2] > 180 && decoded.Data[lp] < 90, "Left region should stay blue.");
        Assert.True(decoded.Data[rp] > 180 && decoded.Data[rp + 2] < 90, "Right region should stay red.");
    }

    [Theory]
    [InlineData(37, 23)]
    [InlineData(1, 1)]
    [InlineData(8, 8)]
    [InlineData(65, 33)]
    public void JpegEncoder_HandlesNonMultipleOfEightSizes(int width, int height)
    {
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = (byte)(i * 37 % 256);
            rgba[i * 4 + 1] = (byte)(i * 91 % 256);
            rgba[i * 4 + 2] = (byte)(i * 13 % 256);
            rgba[i * 4 + 3] = 255;
        }

        byte[] jpeg = JpegEncoder.Encode(rgba, width, height, quality: 80);
        var decoded = ImageResult.FromMemory(jpeg, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    [InlineData(250)]
    public void JpegEncoder_ClampsQualityToSupportedRange(int quality)
    {
        byte[] rgba = SolidRgba(16, 16, 120, 120, 120);
        byte[] jpeg = JpegEncoder.Encode(rgba, 16, 16, quality);
        Assert.True(jpeg.Length > 100);
        Assert.Equal(0xD8, jpeg[1]);
        Assert.Equal(0xD9, jpeg[^1]);
    }

    [Fact]
    public void JpegEncoder_RejectsInvalidBuffers()
    {
        Assert.Throws<ArgumentNullException>(() => JpegEncoder.Encode(null!, 8, 8));
        Assert.Throws<ArgumentOutOfRangeException>(() => JpegEncoder.Encode(new byte[4], 0, 8));
        Assert.Throws<ArgumentException>(() => JpegEncoder.Encode(new byte[10], 8, 8));
    }

    [Fact]
    public void Png16Writer_EncodeRgb_RoundTripsExactPixels()
    {
        const int width = 4, height = 3;
        var rgba = new byte[width * height * 4];
        for (int i = 0; i < width * height; i++)
        {
            rgba[i * 4] = (byte)(10 + i * 15);
            rgba[i * 4 + 1] = (byte)(200 - i * 9);
            rgba[i * 4 + 2] = (byte)(i * 21);
            rgba[i * 4 + 3] = 255;
        }

        byte[] png = Png16Writer.EncodeRgb(rgba, width, height);
        Assert.Equal(0x89, png[0]);
        Assert.Equal((byte)'P', png[1]);

        var decoded = ImageResult.FromMemory(png, ColorComponents.RedGreenBlueAlpha);
        Assert.Equal(width, decoded.Width);
        Assert.Equal(height, decoded.Height);
        Assert.Equal(rgba, decoded.Data);
    }
}
