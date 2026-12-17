using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Application.Helpers;

/// <summary>Exponential backoff: base, 2*base, 4*base ... capped at <c>max</c>.</summary>
public static class BackoffCalculator
{
    public static TimeSpan Compute(int attempt, TimeSpan baseDelay, TimeSpan maxDelay)
    {
        var exponent = Math.Clamp(attempt - 1, 0, 30);
        var ticks = baseDelay.Ticks * Math.Pow(2, exponent);
        return ticks >= maxDelay.Ticks ? maxDelay : TimeSpan.FromTicks((long)ticks);
    }
}

/// <summary>Float32 vector &lt;-&gt; little-endian bytes (explicit endianness so stored vectors are portable).</summary>
public static class VectorCodec
{
    public static byte[] ToBytes(ReadOnlySpan<float> vector)
    {
        var bytes = new byte[vector.Length * sizeof(float)];
        for (var i = 0; i < vector.Length; i++)
        {
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), vector[i]);
        }

        return bytes;
    }

    public static float[] ToFloats(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length % sizeof(float) != 0)
        {
            throw new ArgumentException("Byte length is not a multiple of 4.", nameof(bytes));
        }

        var result = new float[bytes.Length / sizeof(float)];
        for (var i = 0; i < result.Length; i++)
        {
            result[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.Slice(i * sizeof(float), sizeof(float)));
        }

        return result;
    }
}

public static class ContentHasher
{
    public static async Task<string> ComputeSha256HexAsync(Stream stream, CancellationToken ct = default)
    {
        var hash = await SHA256.HashDataAsync(stream, ct);
        return Convert.ToHexStringLower(hash);
    }
}

/// <summary>Business rules for image metadata (issue #1, section 4.3).</summary>
public static partial class ImageRules
{
    public const int MaxDimension = 20_000;
    public const int MaxRelativePathLength = 500;

    public static readonly IReadOnlySet<string> AllowedMimeTypes =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "image/jpeg", "image/png", "image/webp" };

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex Sha256Regex();

    public static bool IsValidSha256(string? value) => value is not null && Sha256Regex().IsMatch(value);

    /// <summary>Relative, forward-slash separated, no traversal. The storage adapter enforces this again.</summary>
    public static void ValidateRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new RequestValidationException("Image path is required.");
        if (path.Length > MaxRelativePathLength)
            throw new RequestValidationException("Image path is too long.");
        if (path.StartsWith('/') || path.Contains('\\') || path.Contains(':') || path.Contains('\0'))
            throw new RequestValidationException("Image path must be a relative, forward-slash separated path.");
        if (path.Split('/').Any(segment => segment is "" or "." or ".."))
            throw new RequestValidationException("Image path contains invalid segments.");
    }
}

public sealed record ValidatedEmbedding(int ChunkIndex, EmbeddingResult Result);

/// <summary>
/// Checks provider output before it is persisted so that vectors from another model, version or dimension
/// can never enter the index (issue #1, sections 5.4 and 13.3). All failures are permanent.
/// </summary>
public static class EmbeddingValidator
{
    public static IReadOnlyList<ValidatedEmbedding> Validate(IReadOnlyList<EmbeddingResult>? results, IndexingSettings settings)
    {
        if (results is null || results.Count == 0)
            throw new IndexingFailureException("Embedding provider returned no vectors.", isTransient: false);

        var validated = new List<ValidatedEmbedding>(results.Count);
        var seen = new HashSet<int>();

        for (var i = 0; i < results.Count; i++)
        {
            var r = results[i];
            if (!string.Equals(r.Model, settings.ModelId, StringComparison.OrdinalIgnoreCase))
                throw new IndexingFailureException($"Unexpected model '{r.Model}', expected '{settings.ModelId}'.", false);
            if (!string.Equals(r.ModelVersion, settings.ModelVersion, StringComparison.OrdinalIgnoreCase))
                throw new IndexingFailureException($"Unexpected model version '{r.ModelVersion}', expected '{settings.ModelVersion}'.", false);
            if (r.Dimensions != settings.ExpectedDimensions || r.Vector.Length != settings.ExpectedDimensions)
                throw new IndexingFailureException(
                    $"Unexpected vector size (declared {r.Dimensions}, actual {r.Vector.Length}, expected {settings.ExpectedDimensions}).", false);

            foreach (var value in r.Vector.Span)
            {
                if (!float.IsFinite(value))
                    throw new IndexingFailureException("Vector contains NaN or infinite values.", false);
            }

            var chunk = r.ChunkIndex ?? i;
            if (chunk < 0 || !seen.Add(chunk))
                throw new IndexingFailureException("Invalid or duplicate chunk index.", false);

            validated.Add(new ValidatedEmbedding(chunk, r));
        }

        return validated;
    }
}
