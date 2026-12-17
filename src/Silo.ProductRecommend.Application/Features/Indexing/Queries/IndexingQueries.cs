using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Features.Indexing.Queries;

public sealed record GetIndexingOverviewQuery(int RecentFailureCount = 20) : IQuery<IndexingOverviewDto>;

public sealed class GetIndexingOverviewHandler(
    IProductImageRepository images,
    IIndexingJobRepository jobs,
    IProductImageEmbeddingRepository embeddings,
    IndexingSettings settings) : IQueryHandler<GetIndexingOverviewQuery, IndexingOverviewDto>
{
    public async Task<IndexingOverviewDto> HandleAsync(GetIndexingOverviewQuery query, CancellationToken ct)
    {
        var counts = await jobs.CountByStatusAsync(ct);
        int Count(IndexingJobStatus s) => counts.TryGetValue(s, out var n) ? n : 0;

        return new IndexingOverviewDto(
            ActiveImages: await images.CountActiveAsync(ct),
            IndexedImages: await embeddings.CountIndexedImagesAsync(settings.ModelId, settings.ModelVersion, ct),
            PendingJobs: Count(IndexingJobStatus.Pending),
            ProcessingJobs: Count(IndexingJobStatus.Processing),
            CompletedJobs: Count(IndexingJobStatus.Completed),
            FailedJobs: Count(IndexingJobStatus.Failed),
            ModelId: settings.ModelId,
            ModelVersion: settings.ModelVersion,
            RecentFailures: await jobs.GetRecentFailedAsync(Math.Clamp(query.RecentFailureCount, 1, 100), ct));
    }
}

public sealed record GetProductIndexingStatusQuery(long ProductId) : IQuery<ProductIndexingStatusDto>;

public sealed class GetProductIndexingStatusHandler(
    IProductImageRepository images,
    IIndexingJobRepository jobs,
    IProductImageEmbeddingRepository embeddings) : IQueryHandler<GetProductIndexingStatusQuery, ProductIndexingStatusDto>
{
    public async Task<ProductIndexingStatusDto> HandleAsync(GetProductIndexingStatusQuery query, CancellationToken ct)
    {
        if (query.ProductId <= 0)
            throw new RequestValidationException("ProductId must be positive.");

        var productImages = await images.GetByProductAsync(query.ProductId, ct);
        var ids = productImages.Select(i => i.Id).ToList();
        var summaries = await embeddings.GetSummariesByImageIdsAsync(ids, ct);
        var latestJobs = await jobs.GetLatestByImageIdsAsync(ids, ct);

        var rows = productImages
            .OrderBy(i => i.RelativePath, StringComparer.Ordinal)
            .Select(i =>
            {
                summaries.TryGetValue(i.Id, out var summary);
                latestJobs.TryGetValue(i.Id, out var job);
                return new ImageIndexingStatusDto(
                    i.Id, i.RelativePath, i.IsActive,
                    summary?.Count ?? 0, summary?.ModelId, summary?.ModelVersion, summary?.LastIndexedAt,
                    job?.Status, job?.LastError);
            })
            .ToList();

        return new ProductIndexingStatusDto(query.ProductId, rows);
    }
}
