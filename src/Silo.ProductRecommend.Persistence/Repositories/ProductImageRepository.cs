using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Repositories;

public sealed class ProductImageRepository(ApplicationDbContext db) : IProductImageRepository
{
    public Task<ProductImage?> GetByIdAsync(long id, CancellationToken ct) =>
        db.ProductImages.FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<ProductImage?> GetByProductAndPathAsync(long productId, string relativePath, CancellationToken ct) =>
        db.ProductImages.FirstOrDefaultAsync(x => x.ProductId == productId && x.RelativePath == relativePath, ct);

    public async Task<IReadOnlyList<ProductImage>> GetByProductAsync(long productId, CancellationToken ct) =>
        await db.ProductImages.AsNoTracking().Where(x => x.ProductId == productId).ToListAsync(ct);

    public async Task AddAsync(ProductImage image, CancellationToken ct)
    {
        db.ProductImages.Add(image);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(ProductImage image, CancellationToken ct)
    {
        if (db.Entry(image).State == EntityState.Detached)
        {
            db.ProductImages.Update(image);
        }

        await db.SaveChangesAsync(ct);
    }

    public Task<ProductImage?> GetByPublicIdAsync(Guid publicId, CancellationToken ct) =>
        db.ProductImages.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == publicId, ct);

    public async Task<IReadOnlyDictionary<long, Guid>> GetPublicIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct)
    {
        var ids = imageIds.ToList();
        return await db.ProductImages.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
    }

    public async Task<IReadOnlyList<ProductImageKey>> GetActiveKeysAsync(CancellationToken ct) =>
        await db.ProductImages.AsNoTracking()
            .Where(x => x.IsActive)
            .Select(x => new ProductImageKey(x.Id, x.ProductId, x.RelativePath))
            .ToListAsync(ct);

    public Task<int> CountActiveAsync(CancellationToken ct) =>
        db.ProductImages.CountAsync(x => x.IsActive, ct);

    public async Task<IReadOnlyList<long>> GetActiveImageIdsWithoutEmbeddingAsync(string modelId, string modelVersion, CancellationToken ct) =>
        await db.ProductImages.AsNoTracking()
            .Where(i => i.IsActive && !db.ProductImageEmbeddings.Any(e =>
                e.ProductImageId == i.Id && e.ModelId == modelId && e.ModelVersion == modelVersion))
            .OrderBy(i => i.Id)
            .Select(i => i.Id)
            .ToListAsync(ct);
}
