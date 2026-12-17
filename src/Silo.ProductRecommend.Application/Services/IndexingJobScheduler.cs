using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Services;

/// <summary>
/// The one place that creates indexing jobs, so "at most one active job per image" is enforced consistently
/// (DRY across registration, re-index and model-change handlers).
/// </summary>
public sealed class IndexingJobScheduler(IIndexingJobRepository jobs, TimeProvider clock)
{
    /// <returns>The new job, or <c>null</c> when the image already has a pending/processing job.</returns>
    public async Task<IndexingJob?> EnqueueAsync(long productImageId, IndexingJobType type, CancellationToken ct)
    {
        if (await jobs.HasActiveJobAsync(productImageId, ct))
        {
            return null;
        }

        var job = IndexingJob.Create(productImageId, type, clock.GetUtcNow().UtcDateTime);
        await jobs.AddAsync(job, ct);
        return job;
    }
}
