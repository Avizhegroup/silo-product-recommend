namespace Silo.ProductRecommend.Application.Dtos;

/// <summary>Product facts read from the authoritative catalogue. LLMs never supply these values.</summary>
public sealed record CatalogProductInfo(
    long ProductId,
    string Title,
    string? Brand,
    string? Category,
    string? Description,
    decimal? Price,
    string? Currency,
    bool InStock,
    IReadOnlyDictionary<string, string> Attributes);

/// <summary>
/// Mandatory constraints. They are enforced in code/SQL after retrieval, never left to a prompt.
/// </summary>
public sealed record RecommendationFilters(
    decimal? MinPrice = null,
    decimal? MaxPrice = null,
    string? Currency = null,
    bool InStockOnly = false,
    IReadOnlyList<string>? ExcludedBrands = null)
{
    public static RecommendationFilters None { get; } = new();

    public IReadOnlyList<string> Excluded => ExcludedBrands ?? [];

    /// <summary>Independent re-check of the constraints (used by evaluation to detect violations).</summary>
    public bool IsSatisfiedBy(decimal? price, string? currency, bool inStock, string? brand)
    {
        if (InStockOnly && !inStock) return false;
        if (!string.IsNullOrWhiteSpace(Currency) && !string.Equals(currency, Currency, StringComparison.OrdinalIgnoreCase)) return false;
        if (MaxPrice is { } max && (price is null || price > max)) return false;
        if (MinPrice is { } min && (price is null || price < min)) return false;
        if (brand is not null && Excluded.Any(b => string.Equals(b, brand, StringComparison.OrdinalIgnoreCase))) return false;
        return true;
    }

    public bool IsSatisfiedBy(CatalogProductInfo p) => IsSatisfiedBy(p.Price, p.Currency, p.InStock, p.Brand);
}

/// <summary>Structured understanding of the customer's request produced by the LLM (validated before use).</summary>
public sealed record SearchRequirements(
    string Summary,
    string? Category,
    IReadOnlyList<string> PreferredBrands,
    IReadOnlyList<string> ExcludedBrands,
    decimal? MaxPrice,
    decimal? MinPrice,
    decimal? TargetPrice,
    string? Currency,
    bool InStockOnly,
    IReadOnlyList<string> Attributes,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Uncertain,
    string? Language)
{
    public static SearchRequirements Empty { get; } = new(
        string.Empty, null, [], [], null, null, null, null, false, [], [], [], null);
}

public sealed record RequirementsRequest(string? QueryText, byte[]? Image, string? ImageMime, string ExplanationLanguage);

public sealed record RerankRequest(
    string? QueryText,
    byte[]? Image,
    string? ImageMime,
    SearchRequirements? Requirements,
    IReadOnlyList<CatalogProductInfo> Candidates,
    string ExplanationLanguage);

public sealed record RerankedItem(
    long ProductId,
    string Explanation,
    IReadOnlyList<string> ConfirmedMatches,
    IReadOnlyList<string> UnverifiedAttributes);

/// <summary>Best first. May contain only a subset of the candidates; callers keep the rest in retrieval order.</summary>
public sealed record RerankResult(IReadOnlyList<RerankedItem> Ordered);

public sealed record RecommendedProductDto(
    int Rank,
    long ProductId,
    string Title,
    string? Brand,
    string? Category,
    decimal? Price,
    string? Currency,
    bool InStock,
    double RelevanceScore,
    string? ImageUrl,
    string? Explanation,
    IReadOnlyList<string> ConfirmedMatches,
    IReadOnlyList<string> UnverifiedAttributes);

public sealed record RecommendationTimingsDto(int EmbeddingMs, int RetrievalMs, int LlmMs, int TotalMs);

public sealed record RecommendationResultDto(
    string QueryId,
    string Mode,
    SearchRequirements? Requirements,
    IReadOnlyList<RecommendedProductDto> Products,
    int Page,
    int PageSize,
    int TotalCount,
    IReadOnlyList<string> Warnings,
    bool UsedRerank,
    string ModelId,
    string ModelVersion,
    RecommendationTimingsDto Timings);

public sealed record ProductImageFile(Stream Content, string MimeType);

public sealed record RecentRecommendationDto(
    string QueryId, string RequestedBy, string? QueryText, string Mode, int ResultCount,
    int TotalMs, bool Degraded, bool UsedRerank, DateTime CreatedAt);

public sealed record MonitoringSummaryDto(
    int WindowHours,
    int Requests,
    int DegradedRequests,
    int P50Ms,
    int P95Ms,
    double AverageEmbeddingMs,
    double AverageLlmMs,
    IReadOnlyList<RecentRecommendationDto> Recent);

public sealed record EvaluationCaseDto(
    long Id, string Name, string QueryText, RecommendationFilters Filters,
    IReadOnlyList<long> ExpectedProductIds, bool IsActive, DateTime CreatedAt);

public sealed record EvaluationRunDto(
    long Id, string Strategy, string ModelId, string ModelVersion, int K, int CaseCount,
    double Recall, double Precision, double Ndcg, double ConstraintViolationRate,
    double AverageLatencyMs, double P95LatencyMs, string StartedBy, DateTime StartedAt, DateTime? CompletedAt);
