using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>One executed recommendation request and its stored result (for GET by id, monitoring and audit).</summary>
public class RecommendationRequest
{
    public const int MaxQueryLength = 1000;

    public long Id { get; set; }

    /// <summary>Public identifier used in URLs ("rec-" + this value without dashes).</summary>
    public Guid PublicId { get; set; } = Guid.NewGuid();

    public string RequestedBy { get; set; } = string.Empty;
    public string? QueryText { get; set; }

    /// <summary>The customer's image is NOT stored; only the fact that one was supplied.</summary>
    public bool HasImage { get; set; }

    public RecommendationMode Mode { get; set; }
    public string? RequirementsJson { get; set; }
    public string ResultJson { get; set; } = "{}";
    public int ResultCount { get; set; }
    public bool UsedRerank { get; set; }

    /// <summary>True when an optional step (requirements/rerank) failed and the result fell back to plain retrieval.</summary>
    public bool Degraded { get; set; }

    public int EmbeddingMs { get; set; }
    public int RetrievalMs { get; set; }
    public int LlmMs { get; set; }
    public int TotalMs { get; set; }
    public DateTime CreatedAt { get; set; }
}
