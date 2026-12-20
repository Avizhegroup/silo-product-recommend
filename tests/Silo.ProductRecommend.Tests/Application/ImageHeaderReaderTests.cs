using Silo.ProductRecommend.Application.Helpers;

namespace Silo.ProductRecommend.Tests.Application;

public class ImageHeaderReaderTests
{
    public static byte[] Png(int width, int height)
    {
        var bytes = new byte[33];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13 }.CopyTo(bytes, 0);
        "IHDR"u8.CopyTo(bytes.AsSpan(12));
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(16), (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(20), (uint)height);
        return bytes;
    }

    /// <summary>JPEG with an APP0 segment, a DHT segment (must be skipped) and then the frame header.</summary>
    public static byte[] Jpeg(int width, int height, byte sofMarker = 0xC0)
    {
        var bytes = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10 };
        bytes.AddRange("JFIF\0"u8.ToArray());
        bytes.AddRange(new byte[] { 1, 1, 0, 0, 1, 0, 1, 0, 0 });
        bytes.AddRange(new byte[] { 0xFF, 0xC4, 0x00, 0x05, 0, 0, 0 });
        bytes.AddRange(new byte[] { 0xFF, sofMarker, 0x00, 0x0B, 0x08, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, 0x01, 0x01, 0x11, 0x00 });
        return bytes.ToArray();
    }

    private static byte[] WebPHeader(string chunk)
    {
        var bytes = new byte[40];
        "RIFF"u8.CopyTo(bytes);
        "WEBP"u8.CopyTo(bytes.AsSpan(8));
        System.Text.Encoding.ASCII.GetBytes(chunk).CopyTo(bytes, 12);
        return bytes;
    }

    public static byte[] WebPExtended(int width, int height)
    {
        var bytes = WebPHeader("VP8X");
        var w = width - 1; var h = height - 1;
        bytes[24] = (byte)w; bytes[25] = (byte)(w >> 8); bytes[26] = (byte)(w >> 16);
        bytes[27] = (byte)h; bytes[28] = (byte)(h >> 8); bytes[29] = (byte)(h >> 16);
        return bytes;
    }

    public static byte[] WebPLossless(int width, int height)
    {
        var bytes = WebPHeader("VP8L");
        bytes[20] = 0x2F;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(21), (uint)(width - 1) | ((uint)(height - 1) << 14));
        return bytes;
    }

    public static byte[] WebPLossy(int width, int height)
    {
        var bytes = WebPHeader("VP8 ");
        bytes[23] = 0x9D; bytes[24] = 0x01; bytes[25] = 0x2A;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(26), (ushort)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(28), (ushort)height);
        return bytes;
    }

    [Fact]
    public void Png_ReadsWidthAndHeight() => Assert.Equal((640, 480), ImageHeaderReader.TryReadSize(Png(640, 480)));

    [Theory]
    [InlineData(0xC0)] // baseline
    [InlineData(0xC1)] // extended sequential
    [InlineData(0xC2)] // progressive
    public void Jpeg_ReadsTheFrameHeader_SkippingOtherSegments(int marker) =>
        Assert.Equal((1920, 1080), ImageHeaderReader.TryReadSize(Jpeg(1920, 1080, (byte)marker)));

    [Fact]
    public void WebP_AllThreeVariants_AreRecognised()
    {
        Assert.Equal((800, 600), ImageHeaderReader.TryReadSize(WebPExtended(800, 600)));
        Assert.Equal((321, 123), ImageHeaderReader.TryReadSize(WebPLossless(321, 123)));
        Assert.Equal((1024, 768), ImageHeaderReader.TryReadSize(WebPLossy(1024, 768)));
    }

    [Fact]
    public void LargeDimensions_AreSupported() => Assert.Equal((16000, 12000), ImageHeaderReader.TryReadSize(WebPExtended(16000, 12000)));

    [Fact]
    public void Truncated_Unsupported_OrBrokenData_ReturnsNull()
    {
        Assert.Null(ImageHeaderReader.TryReadSize([]));
        Assert.Null(ImageHeaderReader.TryReadSize(Png(10, 10).AsSpan(0, 20)));            // cut inside IHDR
        Assert.Null(ImageHeaderReader.TryReadSize("GIF89a......"u8));                      // not a supported type
        Assert.Null(ImageHeaderReader.TryReadSize(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 })); // JPEG with no frame header
        Assert.Null(ImageHeaderReader.TryReadSize(Png(0, 10)));                            // zero width is not an image size
        Assert.Null(ImageHeaderReader.TryReadSize(WebPLossy(0, 0)));
    }

    [Fact]
    public void Png_WithoutIhdr_ReturnsNull()
    {
        var data = Png(10, 10);
        data[12] = (byte)'X';
        Assert.Null(ImageHeaderReader.TryReadSize(data));
    }
}
