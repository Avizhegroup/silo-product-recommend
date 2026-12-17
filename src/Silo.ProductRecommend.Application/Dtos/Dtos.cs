using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Dtos;

public sealed record IndexingJobDto(
    long JobId,
    long ProductImageId,
    long ProductId,
    IndexingJobType JobType,
    IndexingJobStatus Status,
    int AttemptCount,
    string? LastError,
    DateTime UpdatedAt);

public sealed record EmbeddingSummaryDto(int Count, string ModelId, string ModelVersion, DateTime LastIndexedAt);

public sealed record IndexingOverviewDto(
    int ActiveImages,
    int IndexedImages,
    int PendingJobs,
    int ProcessingJobs,
    int CompletedJobs,
    int FailedJobs,
    string ModelId,
    string ModelVersion,
    IReadOnlyList<IndexingJobDto> RecentFailures);

public sealed record ImageIndexingStatusDto(
    long ImageId,
    string RelativePath,
    bool IsActive,
    int EmbeddingCount,
    string? ModelId,
    string? ModelVersion,
    DateTime? LastIndexedAt,
    IndexingJobStatus? LatestJobStatus,
    string? LastError);

public sealed record ProductIndexingStatusDto(long ProductId, IReadOnlyList<ImageIndexingStatusDto> Images);
