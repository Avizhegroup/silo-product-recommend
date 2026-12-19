using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Persistence.Repositories;

/// <summary>
/// Exact (brute-force) cosine search: streams the stored vectors of the requested model id + version and keeps the
/// best <c>top</c> in a small heap. Correct and dependency-free; cost grows linearly with the number of image chunks.
/// This class is the ONLY place that knows how vectors are searched, so it can be replaced by SQL Server 2025
/// <c>VECTOR_DISTANCE</c> or an ANN index without touching handlers (see README, "Scaling vector search").
/// </summary>
public sealed class VectorSearchRepository(ApplicationDbContext db) : IVectorSearchRepository
{
    public async Task<IReadOnlyList<VectorHit>> SearchAsync(
        float[] queryVector, string modelId, string modelVersion, int top, CancellationToken ct)
    {
        if (top < 1) return [];

        var heap = new PriorityQueue<VectorHit, float>(); // min-heap on score: the root is the weakest kept hit

        var rows = db.ProductImageEmbeddings.AsNoTracking()
            .Where(e => e.ModelId == modelId && e.ModelVersion == modelVersion
                        && e.Dimensions == queryVector.Length && e.ProductImage!.IsActive)
            .Select(e => new { e.ProductImageId, e.ProductId, e.ChunkIndex, e.Vector })
            .AsAsyncEnumerable();

        await foreach (var row in rows.WithCancellation(ct))
        {
            var score = VectorMath.DotWithStored(queryVector, row.Vector);
            if (float.IsNaN(score)) continue; // corrupt row (wrong byte length): never let it win

            if (heap.Count < top)
            {
                heap.Enqueue(new VectorHit(row.ProductImageId, row.ProductId, row.ChunkIndex, score), score);
            }
            else if (heap.TryPeek(out _, out var weakest) && score > weakest)
            {
                heap.Dequeue();
                heap.Enqueue(new VectorHit(row.ProductImageId, row.ProductId, row.ChunkIndex, score), score);
            }
        }

        var hits = new List<VectorHit>(heap.Count);
        while (heap.TryDequeue(out var hit, out _)) hits.Add(hit);
        return hits.OrderByDescending(h => h.Score).ThenBy(h => h.ProductImageId).ThenBy(h => h.ChunkIndex).ToList();
    }
}
