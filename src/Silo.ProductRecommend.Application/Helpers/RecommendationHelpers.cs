using System.Buffers.Binary;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;

namespace Silo.ProductRecommend.Application.Helpers;

/// <summary>Shared JSON settings for stored results and evaluation payloads.</summary>
public static class RecommendationJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        Converters = { new JsonStringEnumConverter() }
    };
}

public static class VectorMath
{
    /// <summary>Returns a unit-length copy. A zero vector is rejected: it cannot be compared.</summary>
    public static float[] Normalize(ReadOnlySpan<float> vector)
    {
        double sum = 0;
        foreach (var v in vector) sum += (double)v * v;
        if (sum <= 0 || double.IsNaN(sum) || double.IsInfinity(sum))
            throw new ArgumentException("Vector cannot be normalised (zero, NaN or infinite).", nameof(vector));

        var norm = (float)Math.Sqrt(sum);
        var result = new float[vector.Length];
        for (var i = 0; i < vector.Length; i++) result[i] = vector[i] / norm;
        return result;
    }

    public static float Dot(ReadOnlySpan<float> a, ReadOnlySpan<float> b)
    {
        if (a.Length != b.Length) throw new ArgumentException("Vector length mismatch.");
        double sum = 0;
        for (var i = 0; i < a.Length; i++) sum += (double)a[i] * b[i];
        return (float)sum;
    }

    /// <summary>Dot product of a float query and a stored little-endian float32 vector, without allocating.</summary>
    public static float DotWithStored(ReadOnlySpan<float> query, ReadOnlySpan<byte> stored)
    {
        if (stored.Length != query.Length * sizeof(float)) return float.NaN;
        double sum = 0;
        for (var i = 0; i < query.Length; i++)
        {
            sum += (double)query[i] * BinaryPrimitives.ReadSingleLittleEndian(stored.Slice(i * sizeof(float), sizeof(float)));
        }

        return (float)sum;
    }
}

/// <summary>Detects the REAL image type from magic bytes; the client-supplied content type is never trusted.</summary>
public static class ImageSniffer
{
    public static string? Detect(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF) return "image/jpeg";
        if (bytes.Length >= 8 && bytes[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return "image/png";
        if (bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) && bytes.Slice(8, 4).SequenceEqual("WEBP"u8)) return "image/webp";
        return null;
    }
}

/// <summary>Reciprocal Rank Fusion: merges ranked lists without needing comparable scores.</summary>
public static class ReciprocalRankFusion
{
    public static IReadOnlyList<(long Id, double Score)> Fuse(IReadOnlyList<IReadOnlyList<long>> rankedLists, int k)
    {
        var scores = new Dictionary<long, double>();
        foreach (var list in rankedLists)
        {
            var seen = new HashSet<long>();
            var rank = 0;
            foreach (var id in list)
            {
                if (!seen.Add(id)) continue; // a duplicate must not be counted twice
                rank++;
                scores[id] = scores.GetValueOrDefault(id) + 1.0 / (k + rank);
            }
        }

        return scores.Select(kv => (Id: kv.Key, Score: kv.Value))
            .OrderByDescending(x => x.Score)
            .ThenBy(x => x.Id)
            .ToList();
    }
}

/// <summary>Offline retrieval-quality metrics with binary relevance (issue #1, section 14).</summary>
public static class RankingMetrics
{
    public static double RecallAtK(IReadOnlySet<long> relevant, IReadOnlyList<long> ranked, int k)
    {
        if (relevant.Count == 0 || k <= 0) return 0;
        return (double)ranked.Take(k).Count(relevant.Contains) / relevant.Count;
    }

    public static double PrecisionAtK(IReadOnlySet<long> relevant, IReadOnlyList<long> ranked, int k)
    {
        if (k <= 0) return 0;
        return (double)ranked.Take(k).Count(relevant.Contains) / k;
    }

    public static double NdcgAtK(IReadOnlySet<long> relevant, IReadOnlyList<long> ranked, int k)
    {
        if (relevant.Count == 0 || k <= 0) return 0;
        double dcg = 0;
        var i = 0;
        foreach (var id in ranked.Take(k))
        {
            i++;
            if (relevant.Contains(id)) dcg += 1.0 / Math.Log2(i + 1);
        }

        double ideal = 0;
        for (var j = 1; j <= Math.Min(relevant.Count, k); j++) ideal += 1.0 / Math.Log2(j + 1);
        return ideal == 0 ? 0 : dcg / ideal;
    }

    /// <summary>Nearest-rank percentile (p in 0..100). Empty input gives 0.</summary>
    public static int Percentile(IReadOnlyCollection<int> values, double p)
    {
        if (values.Count == 0) return 0;
        var sorted = values.Order().ToArray();
        var rank = (int)Math.Ceiling(p / 100.0 * sorted.Length);
        return sorted[Math.Clamp(rank, 1, sorted.Length) - 1];
    }
}

/// <summary>Merges explicit API filters with constraints the LLM extracted. Explicit values always win.</summary>
public static class FilterMerger
{
    public static RecommendationFilters Merge(RecommendationFilters explicitFilters, SearchRequirements? requirements)
    {
        if (requirements is null) return explicitFilters;

        var excluded = explicitFilters.Excluded
            .Concat(requirements.ExcludedBrands)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // TargetPrice ("around 300") is a preference, not a constraint, so it is intentionally not merged.
        return explicitFilters with
        {
            MaxPrice = explicitFilters.MaxPrice ?? requirements.MaxPrice,
            MinPrice = explicitFilters.MinPrice ?? requirements.MinPrice,
            Currency = string.IsNullOrWhiteSpace(explicitFilters.Currency) ? requirements.Currency : explicitFilters.Currency,
            InStockOnly = explicitFilters.InStockOnly || requirements.InStockOnly,
            ExcludedBrands = excluded
        };
    }
}

/// <summary>Extracts the JSON object from an LLM reply that may be wrapped in prose or code fences.</summary>
public static class ModelJson
{
    public static string? ExtractObject(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    public static JsonDocument ParseObject(string? text)
    {
        var json = ExtractObject(text) ?? throw new LlmOutputException("Model reply contains no JSON object.");
        try
        {
            return JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            throw new LlmOutputException("Model reply is not valid JSON.");
        }
    }

    internal static string? GetString(JsonElement obj, string name, int maxLength)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.String) return null;
        var value = p.GetString()?.Trim();
        if (string.IsNullOrEmpty(value)) return null;
        return value.Length <= maxLength ? value : value[..maxLength];
    }

    internal static IReadOnlyList<string> GetStrings(JsonElement obj, string name, int maxItems, int maxLength)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var p) || p.ValueKind != JsonValueKind.Array) return [];
        return p.EnumerateArray()
            .Where(e => e.ValueKind == JsonValueKind.String)
            .Select(e => e.GetString()?.Trim())
            .Where(s => !string.IsNullOrEmpty(s))
            .Select(s => s!.Length <= maxLength ? s : s[..maxLength])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(maxItems)
            .ToList();
    }

    internal static decimal? GetPrice(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(name, out var p)) return null;
        decimal value;
        switch (p.ValueKind)
        {
            case JsonValueKind.Number when p.TryGetDecimal(out value): break;
            case JsonValueKind.String when decimal.TryParse(p.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out value): break;
            default: return null;
        }

        return value >= 0 ? value : null;
    }

    internal static bool GetBool(JsonElement obj, string name) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.True;
}

/// <summary>Turns the LLM's JSON into a validated <see cref="SearchRequirements"/>; unknown or malformed parts are dropped.</summary>
public static class SearchRequirementsParser
{
    public static SearchRequirements Parse(string? modelReply)
    {
        using var doc = ModelJson.ParseObject(modelReply);
        var root = doc.RootElement;

        var maxPrice = ModelJson.GetPrice(root, "maxPrice");
        var minPrice = ModelJson.GetPrice(root, "minPrice");
        if (maxPrice is { } max && minPrice is { } min && min > max)
        {
            minPrice = null; // contradictory: do not turn a model mistake into an empty result
        }

        return new SearchRequirements(
            Summary: ModelJson.GetString(root, "summary", 500) ?? string.Empty,
            Category: ModelJson.GetString(root, "category", 200),
            PreferredBrands: ModelJson.GetStrings(root, "preferredBrands", 10, 100),
            ExcludedBrands: ModelJson.GetStrings(root, "excludedBrands", 10, 100),
            MaxPrice: maxPrice,
            MinPrice: minPrice,
            TargetPrice: ModelJson.GetPrice(root, "targetPrice"),
            Currency: ModelJson.GetString(root, "currency", 10),
            InStockOnly: ModelJson.GetBool(root, "inStockOnly"),
            Attributes: ModelJson.GetStrings(root, "attributes", 15, 200),
            Notes: ModelJson.GetStrings(root, "notes", 10, 300),
            Uncertain: ModelJson.GetStrings(root, "uncertain", 10, 300),
            Language: ModelJson.GetString(root, "language", 10));
    }
}

/// <summary>Validates the LLM re-ranking: unknown (hallucinated) product ids are discarded, duplicates ignored.</summary>
public static class RerankResultParser
{
    public static RerankResult Parse(string? modelReply, IReadOnlySet<long> allowedProductIds)
    {
        using var doc = ModelJson.ParseObject(modelReply);
        var root = doc.RootElement;

        if (!root.TryGetProperty("ranking", out var ranking) || ranking.ValueKind != JsonValueKind.Array)
            throw new LlmOutputException("Re-rank reply has no 'ranking' array.");

        var seen = new HashSet<long>();
        var items = new List<RerankedItem>();
        foreach (var entry in ranking.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object ||
                !entry.TryGetProperty("productId", out var idElement) ||
                !TryReadId(idElement, out var id) ||
                !allowedProductIds.Contains(id) ||
                !seen.Add(id))
            {
                continue;
            }

            items.Add(new RerankedItem(
                id,
                ModelJson.GetString(entry, "explanation", 600) ?? string.Empty,
                ModelJson.GetStrings(entry, "confirmedMatches", 8, 200),
                ModelJson.GetStrings(entry, "unverifiedAttributes", 8, 200)));
        }

        if (items.Count == 0)
            throw new LlmOutputException("Re-rank reply contains no valid candidate ids.");

        return new RerankResult(items);
    }

    private static bool TryReadId(JsonElement e, out long id)
    {
        id = 0;
        return e.ValueKind switch
        {
            JsonValueKind.Number => e.TryGetInt64(out id),
            JsonValueKind.String => long.TryParse(e.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out id),
            _ => false
        };
    }
}
