using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Repositories;

public sealed class ProductImageEmbeddingRepository(ApplicationDbContext db) : IProductImageEmbeddingRepository
{
    public async Task ReplaceForImageAsync(long productImageId, IReadOnlyList<ProductImageEmbedding> embeddings, CancellationToken ct)
    {
        var existing = await db.ProductImageEmbeddings.Where(e => e.ProductImageId == productImageId).ToListAsync(ct);
        db.ProductImageEmbeddings.RemoveRange(existing);

        // Separate save: EF may order inserts before deletes, which would trip the unique index.
        await db.SaveChangesAsync(ct);

        db.ProductImageEmbeddings.AddRange(embeddings);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyDictionary<long, EmbeddingSummaryDto>> GetSummariesByImageIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct)
    {
        var ids = imageIds.ToList();
        var rows = await db.ProductImageEmbeddings.AsNoTracking()
            .Where(e => ids.Contains(e.ProductImageId))
            .GroupBy(e => e.ProductImageId)
            .Select(g => new
            {
                ImageId = g.Key,
                Count = g.Count(),
                ModelId = g.Max(x => x.ModelId),
                ModelVersion = g.Max(x => x.ModelVersion),
                Last = g.Max(x => x.CreatedAt)
            })
            .ToListAsync(ct);

        return rows.ToDictionary(r => r.ImageId, r => new EmbeddingSummaryDto(r.Count, r.ModelId, r.ModelVersion, r.Last));
    }

    public Task<int> CountIndexedImagesAsync(string modelId, string modelVersion, CancellationToken ct) =>
        db.ProductImageEmbeddings.AsNoTracking()
            .Where(e => e.ModelId == modelId && e.ModelVersion == modelVersion && e.ProductImage!.IsActive)
            .Select(e => e.ProductImageId)
            .Distinct()
            .CountAsync(ct);
}
