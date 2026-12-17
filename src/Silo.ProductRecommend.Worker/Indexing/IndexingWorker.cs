using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;

namespace Silo.ProductRecommend.Worker.Indexing;

/// <summary>
/// Background loop: enqueue images missing vectors for the configured model, recover abandoned jobs,
/// then drain due jobs one by one. Each step runs in its own DI scope (fresh DbContext).
/// </summary>
public sealed class IndexingWorker(IServiceScopeFactory scopeFactory, IndexingSettings settings, ILogger<IndexingWorker> logger)
    : BackgroundService
{
    private static readonly TimeSpan RecoveryInterval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await TryAsync(sp => sp.GetRequiredService<IDispatcher>()
            .SendAsync(new ReindexOutdatedImagesCommand("system"), stoppingToken), "startup re-index check");

        var nextRecovery = DateTime.UtcNow;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= nextRecovery)
            {
                await TryAsync(sp => sp.GetRequiredService<IDispatcher>()
                    .SendAsync(new RecoverAbandonedJobsCommand(), stoppingToken), "recover abandoned jobs");
                nextRecovery = DateTime.UtcNow + RecoveryInterval;
            }

            var processedAny = false;
            try
            {
                using var scope = scopeFactory.CreateScope();
                var result = await scope.ServiceProvider.GetRequiredService<IDispatcher>()
                    .SendAsync(new ProcessNextIndexingJobCommand(), stoppingToken);

                processedAny = result.Outcome != ProcessJobOutcome.NoJobAvailable;
                if (processedAny)
                {
                    logger.LogInformation("Indexing job {JobId}: {Outcome}", result.JobId, result.Outcome);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Indexing iteration failed.");
            }

            if (!processedAny)
            {
                try { await Task.Delay(settings.PollInterval, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private async Task TryAsync(Func<IServiceProvider, Task> action, string name)
    {
        try
        {
            using var scope = scopeFactory.CreateScope();
            await action(scope.ServiceProvider);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            logger.LogError(ex, "Worker step failed: {Step}", name);
        }
    }
}
