namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>A labelled query: which products are acceptable answers (issue #1, section 14).</summary>
public class EvaluationCase
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string QueryText { get; set; } = string.Empty;

    /// <summary>JSON <c>RecommendationFilters</c> applied to this case (nullable = no filters).</summary>
    public string? FiltersJson { get; set; }

    /// <summary>JSON array of product ids judged relevant.</summary>
    public string ExpectedProductIdsJson { get; set; } = "[]";

    public bool IsActive { get; set; } = true;
    public string CreatedBy { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
}

public class EvaluationRun
{
    public long Id { get; set; }

    /// <summary>"RetrievalOnly" or "Full" (retrieval + LLM steps).</summary>
    public string Strategy { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;
    public string ModelVersion { get; set; } = string.Empty;
    public int K { get; set; }
    public int CaseCount { get; set; }
    public double Recall { get; set; }
    public double Precision { get; set; }
    public double Ndcg { get; set; }

    /// <summary>Share of returned products that violate the case's hard filters (must stay 0).</summary>
    public double ConstraintViolationRate { get; set; }

    public double AverageLatencyMs { get; set; }
    public double P95LatencyMs { get; set; }
    public string StartedBy { get; set; } = string.Empty;
    public DateTime StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
}

public class EvaluationCaseResult
{
    public long Id { get; set; }
    public long EvaluationRunId { get; set; }
    public EvaluationRun? EvaluationRun { get; set; }
    public long EvaluationCaseId { get; set; }
    public string ReturnedProductIdsJson { get; set; } = "[]";
    public double Recall { get; set; }
    public double Precision { get; set; }
    public double Ndcg { get; set; }
    public int ConstraintViolations { get; set; }
    public int LatencyMs { get; set; }
    public string? Error { get; set; }
}
