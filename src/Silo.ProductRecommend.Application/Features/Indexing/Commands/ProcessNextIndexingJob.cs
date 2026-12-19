using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Features.Indexing.Commands;

public enum ProcessJobOutcome { NoJobAvailable, Completed, WillRetry, Failed }

public sealed record ProcessJobResult(ProcessJobOutcome Outcome, long? JobId = null, int EmbeddingCount = 0, string? Error = null)
{
    public static ProcessJobResult None { get; } = new(ProcessJobOutcome.NoJobAvailable);
}

/// <summary>One worker iteration: claim a due job, embed its image, persist vectors, finish or reschedule the job.</summary>
public sealed record ProcessNextIndexingJobCommand : ICommand<ProcessJobResult>;

public sealed class ProcessNextIndexingJobHandler(
    IIndexingJobRepository jobs,
    IProductImageRepository images,
    IProductImageEmbeddingRepository embeddings,
    IImageStorage storage,
    IMultimodalEmbeddingService embeddingService,
    ITransactionRunner tx,
    IndexingSettings settings,
    TimeProvider clock) : ICommandHandler<ProcessNextIndexingJobCommand, ProcessJobResult>
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<ProcessJobResult> HandleAsync(ProcessNextIndexingJobCommand command, CancellationToken ct)
    {
        var job = await jobs.TryClaimNextAsync(Now, settings.LeaseDuration, ct);
        if (job is null)
        {
            return ProcessJobResult.None;
        }

        var jobId = job.Id;
        try
        {
            var image = await images.GetByIdAsync(job.ProductImageId, ct);
            if (image is null || !image.IsActive)
            {
                throw new IndexingFailureException("Image not found or inactive.", isTransient: false);
            }

            var results = await EmbedAsync(image, ct);
            var validated = EmbeddingValidator.Validate(results, settings);
            var entities = validated.Select(v => ToEntity(image, v)).ToList();

            // Vectors and job completion commit together: a crash can never leave "indexed" without vectors.
            await tx.ExecuteAsync(async () =>
            {
                await embeddings.ReplaceForImageAsync(image.Id, entities, ct);
                job.Complete(Now);
                await jobs.UpdateAsync(job, ct);
                return true;
            });

            RecommendationMetrics.RecordIndexingJob("completed");
            return new ProcessJobResult(ProcessJobOutcome.Completed, jobId, entities.Count);
        }
        catch (OperationCanceledException)
        {
            // Shutdown: leave the job Processing; lease expiry will recover it.
            throw;
        }
        catch (IndexingFailureException ex)
        {
            return await FailAsync(jobId, ex.Message, ex.IsTransient, ct);
        }
        catch (EmbeddingProviderException ex)
        {
            return await FailAsync(jobId, ex.Message, ex.IsTransient, ct);
        }
        catch (FileNotFoundException)
        {
            return await FailAsync(jobId, "Image file not found in storage.", isTransient: false, ct);
        }
        catch (Exception ex)
        {
            // Only the type name is stored: messages may carry paths or payload fragments.
            return await FailAsync(jobId, $"Unexpected error: {ex.GetType().Name}", isTransient: true, ct);
        }
    }

    private async Task<IReadOnlyList<EmbeddingResult>> EmbedAsync(ProductImage image, CancellationToken ct)
    {
        await using var stream = await storage.OpenReadAsync(image.RelativePath, ct);
        return await embeddingService.EmbedImageAsync(stream, image.MimeType, ct);
    }

    private ProductImageEmbedding ToEntity(ProductImage image, ValidatedEmbedding v) => new()
    {
        ProductImageId = image.Id,
        ProductId = image.ProductId,
        ModelId = settings.ModelId,
        ModelVersion = settings.ModelVersion,
        Dimensions = settings.ExpectedDimensions,
        ChunkIndex = v.ChunkIndex,
        Vector = VectorCodec.ToBytes(v.Result.Vector.Span),
        Normalization = settings.Normalization,
        PreprocessingConfig = settings.PreprocessingConfig,
        SourceContentHash = image.ContentHash,
        CreatedAt = Now
    };

    private async Task<ProcessJobResult> FailAsync(long jobId, string error, bool isTransient, CancellationToken ct)
    {
        // Reload: the failed transaction may have left unsaved tracked changes behind.
        var job = await jobs.GetByIdAsync(jobId, ct)
            ?? throw new InvalidOperationException($"Job {jobId} disappeared while processing.");

        var delay = BackoffCalculator.Compute(job.AttemptCount, settings.BaseRetryDelay, settings.MaxRetryDelay);
        var status = job.RegisterFailure(error, isTransient, settings.MaxAttempts, Now, delay);
        await jobs.UpdateAsync(job, ct);
        RecommendationMetrics.RecordIndexingJob(status == IndexingJobStatus.Failed ? "failed" : "retry");

        return new ProcessJobResult(
            status == IndexingJobStatus.Failed ? ProcessJobOutcome.Failed : ProcessJobOutcome.WillRetry,
            jobId,
            Error: job.LastError);
    }
}
