using System.Buffers.Binary;

namespace Silo.ProductRecommend.Application.Helpers;

/// <summary>
/// Reads the pixel size of a JPEG, PNG or WebP image from its header bytes (no imaging library needed). Returns null
/// for anything it cannot parse, so a corrupt or unsupported file is skipped instead of being registered with a guess.
/// </summary>
public static class ImageHeaderReader
{
    public static (int Width, int Height)? TryReadSize(ReadOnlySpan<byte> data) => ImageSniffer.Detect(data) switch
    {
        "image/png" => Png(data),
        "image/jpeg" => Jpeg(data),
        "image/webp" => WebP(data),
        _ => null
    };

    private static (int, int)? Valid(long w, long h) =>
        w is > 0 and <= int.MaxValue && h is > 0 and <= int.MaxValue ? ((int)w, (int)h) : null;

    // PNG: signature(8) + IHDR chunk: length(4) "IHDR"(4) width(4, big endian) height(4, big endian)
    private static (int, int)? Png(ReadOnlySpan<byte> d)
    {
        if (d.Length < 24 || !d.Slice(12, 4).SequenceEqual("IHDR"u8)) return null;
        return Valid(BinaryPrimitives.ReadUInt32BigEndian(d[16..]), BinaryPrimitives.ReadUInt32BigEndian(d[20..]));
    }

    // JPEG: walk the marker segments until a start-of-frame (SOF) segment, which holds height then width.
    private static (int, int)? Jpeg(ReadOnlySpan<byte> d)
    {
        var i = 2;
        while (i + 3 < d.Length)
        {
            if (d[i] != 0xFF) { i++; continue; }

            var marker = d[i + 1];
            if (marker == 0xFF) { i++; continue; }                                   // fill byte
            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7)) { i += 2; continue; } // markers without a length
            if (marker == 0xD9 || marker == 0xDA) return null;                       // end of image / start of scan: no frame found

            var length = (d[i + 2] << 8) | d[i + 3];
            if (marker is >= 0xC0 and <= 0xCF and not 0xC4 and not 0xC8 and not 0xCC)
            {
                if (i + 9 > d.Length) return null;
                var height = (d[i + 5] << 8) | d[i + 6];
                var width = (d[i + 7] << 8) | d[i + 8];
                return Valid(width, height);
            }

            if (length < 2) return null;
            i += 2 + length;
        }

        return null;
    }

    // WebP: "RIFF" size "WEBP" then the first chunk, which is VP8 (lossy), VP8L (lossless) or VP8X (extended).
    private static (int, int)? WebP(ReadOnlySpan<byte> d)
    {
        if (d.Length < 30) return null;
        var chunk = d.Slice(12, 4);

        if (chunk.SequenceEqual("VP8 "u8))
        {
            if (d[23] != 0x9D || d[24] != 0x01 || d[25] != 0x2A) return null;
            return Valid(BinaryPrimitives.ReadUInt16LittleEndian(d[26..]) & 0x3FFF, BinaryPrimitives.ReadUInt16LittleEndian(d[28..]) & 0x3FFF);
        }

        if (chunk.SequenceEqual("VP8L"u8))
        {
            if (d[20] != 0x2F) return null;
            var bits = BinaryPrimitives.ReadUInt32LittleEndian(d[21..]);
            return Valid((bits & 0x3FFF) + 1, ((bits >> 14) & 0x3FFF) + 1);
        }

        if (chunk.SequenceEqual("VP8X"u8))
        {
            var width = (d[24] | (d[25] << 8) | (d[26] << 16)) + 1;
            var height = (d[27] | (d[28] << 8) | (d[29] << 16)) + 1;
            return Valid(width, height);
        }

        return null;
    }
}
