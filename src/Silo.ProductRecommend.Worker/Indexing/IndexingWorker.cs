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
        var nextScan = DateTime.UtcNow; // first scan runs immediately; it only runs again if ScanInterval > 0
        var nextRecovery = DateTime.UtcNow;
        var startupCheckDone = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= nextScan)
            {
                await TryAsync(async sp =>
                {
                    var result = await sp.GetRequiredService<IDispatcher>().SendAsync(new ScanImageFolderCommand("system"), stoppingToken);
                    logger.LogInformation(
                        "Image folder scan: {Created} new, {Updated} changed, {Unchanged} unchanged, {Skipped} skipped, {Deactivated} deactivated.",
                        result.Created, result.Updated, result.Unchanged, result.Skipped, result.Deactivated);
                    if (result.DeactivationSkipped)
                        logger.LogWarning("Image folder scan found no files, so missing images were NOT deactivated. Is the folder mounted?");
                }, "scan image folder");

                nextScan = settings.ScanInterval > TimeSpan.Zero ? DateTime.UtcNow + settings.ScanInterval : DateTime.MaxValue;
            }

            if (!startupCheckDone)
            {
                startupCheckDone = true;
                await TryAsync(sp => sp.GetRequiredService<IDispatcher>()
                    .SendAsync(new ReindexOutdatedImagesCommand("system"), stoppingToken), "startup re-index check");
            }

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
