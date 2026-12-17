using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>
/// Durable, SQL-backed indexing job. State transitions are guarded here so that handlers and the
/// repository cannot put a job into an impossible state.
/// </summary>
public class IndexingJob
{
    public const int MaxErrorLength = 500;

    public long Id { get; set; }
    public long ProductImageId { get; set; }
    public ProductImage? ProductImage { get; set; }
    public IndexingJobType JobType { get; set; }
    public IndexingJobStatus Status { get; set; }

    /// <summary>Incremented when a worker claims the job.</summary>
    public int AttemptCount { get; set; }

    public DateTime NextAttemptAt { get; set; }
    public DateTime? LeaseExpiresAt { get; set; }

    /// <summary>Sanitised error text; never stack traces or provider payloads.</summary>
    public string? LastError { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool IsActive => Status is IndexingJobStatus.Pending or IndexingJobStatus.Processing;

    public static IndexingJob Create(long productImageId, IndexingJobType type, DateTime now) => new()
    {
        ProductImageId = productImageId,
        JobType = type,
        Status = IndexingJobStatus.Pending,
        NextAttemptAt = now,
        CreatedAt = now,
        UpdatedAt = now
    };

    public void Complete(DateTime now)
    {
        EnsureProcessing();
        Status = IndexingJobStatus.Completed;
        LeaseExpiresAt = null;
        LastError = null;
        UpdatedAt = now;
    }

    /// <summary>
    /// Records a failed attempt. Transient failures go back to <c>Pending</c> with <paramref name="retryDelay"/>
    /// until <paramref name="maxAttempts"/> is reached; everything else is dead-lettered as <c>Failed</c>.
    /// </summary>
    public IndexingJobStatus RegisterFailure(string error, bool isTransient, int maxAttempts, DateTime now, TimeSpan retryDelay)
    {
        EnsureProcessing();
        LastError = Sanitize(error);
        LeaseExpiresAt = null;
        UpdatedAt = now;

        if (!isTransient || AttemptCount >= maxAttempts)
        {
            Status = IndexingJobStatus.Failed;
        }
        else
        {
            Status = IndexingJobStatus.Pending;
            NextAttemptAt = now + retryDelay;
        }

        return Status;
    }

    /// <summary>Recovers a job whose worker disappeared. Returns false when the lease is still valid.</summary>
    public bool ReleaseExpiredLease(DateTime now, int maxAttempts)
    {
        if (Status != IndexingJobStatus.Processing || LeaseExpiresAt is null || LeaseExpiresAt > now)
        {
            return false;
        }

        LeaseExpiresAt = null;
        LastError = "Lease expired before the job completed.";
        UpdatedAt = now;

        if (AttemptCount >= maxAttempts)
        {
            Status = IndexingJobStatus.Failed;
        }
        else
        {
            Status = IndexingJobStatus.Pending;
            NextAttemptAt = now;
        }

        return true;
    }

    /// <summary>Administrator action: give a dead-lettered job a fresh set of attempts.</summary>
    public void Requeue(DateTime now)
    {
        if (Status != IndexingJobStatus.Failed)
        {
            throw new InvalidOperationException("Only failed jobs can be requeued.");
        }

        Status = IndexingJobStatus.Pending;
        AttemptCount = 0;
        NextAttemptAt = now;
        LeaseExpiresAt = null;
        LastError = null;
        UpdatedAt = now;
    }

    public static string Sanitize(string? error)
    {
        if (string.IsNullOrWhiteSpace(error))
        {
            return "Unknown error.";
        }

        var singleLine = error.ReplaceLineEndings(" ").Trim();
        return singleLine.Length <= MaxErrorLength ? singleLine : singleLine[..MaxErrorLength];
    }

    private void EnsureProcessing()
    {
        if (Status != IndexingJobStatus.Processing)
        {
            throw new InvalidOperationException($"Job {Id} is {Status}, expected Processing.");
        }
    }
}
