using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Interfaces;

public interface IProductImageRepository
{
    Task<ProductImage?> GetByIdAsync(long id, CancellationToken ct);
    Task<ProductImage?> GetByProductAndPathAsync(long productId, string relativePath, CancellationToken ct);
    Task<IReadOnlyList<ProductImage>> GetByProductAsync(long productId, CancellationToken ct);
    Task AddAsync(ProductImage image, CancellationToken ct);
    Task UpdateAsync(ProductImage image, CancellationToken ct);
    Task<int> CountActiveAsync(CancellationToken ct);
    Task<ProductImage?> GetByPublicIdAsync(Guid publicId, CancellationToken ct);

    /// <summary>Identity of every active image, used to detect files that disappeared from the folder.</summary>
    Task<IReadOnlyList<ProductImageKey>> GetActiveKeysAsync(CancellationToken ct);
    Task<IReadOnlyDictionary<long, Guid>> GetPublicIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct);

    /// <summary>Active images that have no embedding for the given model id AND version.</summary>
    Task<IReadOnlyList<long>> GetActiveImageIdsWithoutEmbeddingAsync(string modelId, string modelVersion, CancellationToken ct);
}

public interface IIndexingJobRepository
{
    Task AddAsync(IndexingJob job, CancellationToken ct);
    Task UpdateAsync(IndexingJob job, CancellationToken ct);
    Task<IndexingJob?> GetByIdAsync(long id, CancellationToken ct);
    Task<bool> HasActiveJobAsync(long productImageId, CancellationToken ct);

    /// <summary>
    /// Atomically claims the oldest due pending job (Pending -> Processing, lease set, attempt incremented).
    /// Safe with several workers: only one of them wins a given job.
    /// </summary>
    Task<IndexingJob?> TryClaimNextAsync(DateTime now, TimeSpan lease, CancellationToken ct);

    Task<IReadOnlyList<IndexingJob>> GetExpiredProcessingAsync(DateTime now, CancellationToken ct);
    Task<IReadOnlyDictionary<IndexingJobStatus, int>> CountByStatusAsync(CancellationToken ct);
    Task<IReadOnlyList<IndexingJobDto>> GetRecentFailedAsync(int take, CancellationToken ct);
    Task<IReadOnlyDictionary<long, IndexingJobDto>> GetLatestByImageIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct);
}

public interface IProductImageEmbeddingRepository
{
    /// <summary>Removes every existing embedding of the image and stores the new ones (idempotent re-index).</summary>
    Task ReplaceForImageAsync(long productImageId, IReadOnlyList<ProductImageEmbedding> embeddings, CancellationToken ct);

    Task<IReadOnlyDictionary<long, EmbeddingSummaryDto>> GetSummariesByImageIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct);
    Task<int> CountIndexedImagesAsync(string modelId, string modelVersion, CancellationToken ct);
}

/// <summary>Unit of work. Implementations must be re-entrant (join an open transaction).</summary>
public interface ITransactionRunner
{
    Task<T> ExecuteAsync<T>(Func<Task<T>> work);
}

public interface IAuditService
{
    Task WriteAsync(string userName, string action, string entityType, string? entityId, string? details, CancellationToken ct);
}

/// <summary>Walks the image folder and describes every file (product id from the folder name, size, hash).</summary>
public interface IProductImageScanner
{
    /// <exception cref="Exceptions.RequestValidationException">The configured folder does not exist.</exception>
    IAsyncEnumerable<ScanEntry> ScanAsync(CancellationToken ct);
}

/// <summary>Reads product images from storage. Implementations must prevent path traversal.</summary>
public interface IImageStorage
{
    /// <exception cref="FileNotFoundException">The file does not exist.</exception>
    Task<Stream> OpenReadAsync(string relativePath, CancellationToken ct);
}

/// <summary>
/// Vendor-independent embedding port (issue #1, section 5.3). Adapters must not leak SDK types and should throw
/// <see cref="Exceptions.EmbeddingProviderException"/> with a correct transient/permanent classification.
/// </summary>
public interface IMultimodalEmbeddingService
{
    Task<EmbeddingResult> EmbedTextQueryAsync(string text, CancellationToken cancellationToken);

    Task<IReadOnlyList<EmbeddingResult>> EmbedImageAsync(Stream image, string contentType, CancellationToken cancellationToken);
}

public sealed record EmbeddingResult(
    ReadOnlyMemory<float> Vector,
    string Model,
    string ModelVersion,
    int Dimensions,
    int? ChunkIndex);
