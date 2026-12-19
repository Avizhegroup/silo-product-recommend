namespace Silo.ProductRecommend.Application;

/// <summary>Behaviour of the recommendation pipeline. Bound from the "Recommendation" section.</summary>
public sealed class RecommendationSettings
{
    public const int AbsoluteMaxShortlist = 20;

    public int DefaultPageSize { get; set; } = 10;
    public int MaxPageSize { get; set; } = 50;
    public int MaxQueryLength { get; set; } = 1000;
    public int MaxQueryImageBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>Image-chunk hits taken from the vector search before aggregation and hard filtering.</summary>
    public int RetrievalCandidates { get; set; } = 300;

    /// <summary>How many top candidates the LLM re-ranks and explains (never more than <see cref="AbsoluteMaxShortlist"/>).</summary>
    public int RerankShortlistSize { get; set; } = 10;

    public bool EnableRequirementsExtraction { get; set; } = true;
    public bool EnableReranking { get; set; } = true;

    /// <summary>Image-only requests normally skip the LLM; set true to analyse the image for requirements as well.</summary>
    public bool AnalyzeImageOnlyRequests { get; set; }

    public int RrfK { get; set; } = 60;

    /// <summary>Optional cosine-similarity floor; candidates below it are dropped.</summary>
    public double? MinSimilarity { get; set; }

    /// <summary>"auto" = answer in the customer's language (Persian when unclear); or a fixed code such as "fa" / "en".</summary>
    public string ExplanationLanguage { get; set; } = "auto";

    public int EffectiveShortlist => Math.Clamp(RerankShortlistSize, 0, AbsoluteMaxShortlist);

    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (MaxPageSize < 1) problems.Add("Recommendation:MaxPageSize must be at least 1.");
        if (DefaultPageSize < 1 || DefaultPageSize > MaxPageSize) problems.Add("Recommendation:DefaultPageSize must be between 1 and MaxPageSize.");
        if (RetrievalCandidates < 1) problems.Add("Recommendation:RetrievalCandidates must be positive.");
        if (RrfK < 1) problems.Add("Recommendation:RrfK must be positive.");
        if (MaxQueryImageBytes < 1) problems.Add("Recommendation:MaxQueryImageBytes must be positive.");
        return problems;
    }
}
