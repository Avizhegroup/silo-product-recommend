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

/// <summary>An image file found by the folder scanner, fully described and hashed.</summary>
public sealed record ScannedImage(
    long ProductId, string RelativePath, string FileName, string MimeType, int Width, int Height, string ContentHash);

/// <summary>
/// One file seen by the scanner. <see cref="ProductId"/> is null when the path does not follow the
/// <c>{productId}/file</c> convention; <see cref="Image"/> is null when the file could not be read or is unsupported.
/// </summary>
public sealed record ScanEntry(string RelativePath, long? ProductId, ScannedImage? Image);

public sealed record ProductImageKey(long Id, long ProductId, string RelativePath);

public sealed record ScanImageFolderResult(
    int Created, int Updated, int Unchanged, int Skipped, int Deactivated, bool DeactivationSkipped);
