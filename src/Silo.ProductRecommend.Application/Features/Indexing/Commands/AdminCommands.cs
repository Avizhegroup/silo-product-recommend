using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Features.Indexing.Commands;

/// <summary>Administrator request: re-index every active image of one product. Returns the number of jobs enqueued.</summary>
public sealed record ReindexProductCommand(long ProductId, string RequestedBy) : ICommand<int>;

public sealed class ReindexProductHandler(
    IProductImageRepository images,
    IndexingJobScheduler scheduler,
    IAuditService audit,
    ITransactionRunner tx) : ICommandHandler<ReindexProductCommand, int>
{
    public async Task<int> HandleAsync(ReindexProductCommand cmd, CancellationToken ct)
    {
        if (cmd.ProductId <= 0)
            throw new RequestValidationException("ProductId must be positive.");

        var enqueued = await tx.ExecuteAsync(async () =>
        {
            var count = 0;
            foreach (var image in (await images.GetByProductAsync(cmd.ProductId, ct)).Where(i => i.IsActive))
            {
                if (await scheduler.EnqueueAsync(image.Id, IndexingJobType.Reindex, ct) is not null)
                {
                    count++;
                }
            }

            return count;
        });

        await audit.WriteAsync(cmd.RequestedBy, "ReindexProduct", "Product", cmd.ProductId.ToString(),
            $"jobs={enqueued}", ct);
        return enqueued;
    }
}

/// <summary>
/// Enqueues images that have no embedding for the currently configured model id + version
/// (model upgrade). Images are never compared across vector spaces.
/// </summary>
public sealed record ReindexOutdatedImagesCommand(string RequestedBy) : ICommand<int>;

public sealed class ReindexOutdatedImagesHandler(
    IProductImageRepository images,
    IndexingJobScheduler scheduler,
    IndexingSettings settings,
    IAuditService audit,
    ITransactionRunner tx) : ICommandHandler<ReindexOutdatedImagesCommand, int>
{
    public async Task<int> HandleAsync(ReindexOutdatedImagesCommand cmd, CancellationToken ct)
    {
        var enqueued = await tx.ExecuteAsync(async () =>
        {
            var count = 0;
            foreach (var imageId in await images.GetActiveImageIdsWithoutEmbeddingAsync(settings.ModelId, settings.ModelVersion, ct))
            {
                if (await scheduler.EnqueueAsync(imageId, IndexingJobType.Reindex, ct) is not null)
                {
                    count++;
                }
            }

            return count;
        });

        if (enqueued > 0)
        {
            await audit.WriteAsync(cmd.RequestedBy, "ReindexOutdatedImages", "ProductImage", null,
                $"jobs={enqueued}; model={settings.ModelId}/{settings.ModelVersion}", ct);
        }

        return enqueued;
    }
}

/// <summary>Gives a dead-lettered job a fresh set of attempts. Returns false if it cannot be requeued.</summary>
public sealed record RetryFailedJobCommand(long JobId, string RequestedBy) : ICommand<bool>;

public sealed class RetryFailedJobHandler(
    IIndexingJobRepository jobs,
    IAuditService audit,
    ITransactionRunner tx,
    TimeProvider clock) : ICommandHandler<RetryFailedJobCommand, bool>
{
    public async Task<bool> HandleAsync(RetryFailedJobCommand cmd, CancellationToken ct)
    {
        var requeued = await tx.ExecuteAsync(async () =>
        {
            var job = await jobs.GetByIdAsync(cmd.JobId, ct);
            if (job is null || job.Status != IndexingJobStatus.Failed)
            {
                return false;
            }

            // Another job for the same image may already be queued; do not create a duplicate active job.
            if (await jobs.HasActiveJobAsync(job.ProductImageId, ct))
            {
                return false;
            }

            job.Requeue(clock.GetUtcNow().UtcDateTime);
            await jobs.UpdateAsync(job, ct);
            return true;
        });

        if (requeued)
        {
            await audit.WriteAsync(cmd.RequestedBy, "RetryIndexingJob", "IndexingJob", cmd.JobId.ToString(), null, ct);
        }

        return requeued;
    }
}
