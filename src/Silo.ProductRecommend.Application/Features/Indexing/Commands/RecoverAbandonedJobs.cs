using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Application.Features.Indexing.Commands;

/// <summary>Returns jobs whose worker vanished (expired lease) to the queue, or dead-letters them past the attempt limit.</summary>
public sealed record RecoverAbandonedJobsCommand : ICommand<int>;

public sealed class RecoverAbandonedJobsHandler(
    IIndexingJobRepository jobs,
    IndexingSettings settings,
    ITransactionRunner tx,
    TimeProvider clock) : ICommandHandler<RecoverAbandonedJobsCommand, int>
{
    public Task<int> HandleAsync(RecoverAbandonedJobsCommand command, CancellationToken ct) =>
        tx.ExecuteAsync(async () =>
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var recovered = 0;

            foreach (var job in await jobs.GetExpiredProcessingAsync(now, ct))
            {
                if (job.ReleaseExpiredLease(now, settings.MaxAttempts))
                {
                    await jobs.UpdateAsync(job, ct);
                    recovered++;
                }
            }

            return recovered;
        });
}
