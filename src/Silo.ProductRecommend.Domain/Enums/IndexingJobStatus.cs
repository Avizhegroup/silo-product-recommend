namespace Silo.ProductRecommend.Domain.Enums;

/// <summary>Lifecycle of a durable indexing job (issue #1, section 6.2).</summary>
public enum IndexingJobStatus
{
    Pending = 0,
    Processing = 1,
    Completed = 2,
    /// <summary>Dead-letter state: permanent error or retries exhausted.</summary>
    Failed = 3
}
