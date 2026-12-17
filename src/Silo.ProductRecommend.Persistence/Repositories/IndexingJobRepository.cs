using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Persistence.Repositories;

public sealed class IndexingJobRepository(ApplicationDbContext db) : IIndexingJobRepository
{
    private const int MaxClaimAttempts = 5;

    public async Task AddAsync(IndexingJob job, CancellationToken ct)
    {
        db.IndexingJobs.Add(job);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateAsync(IndexingJob job, CancellationToken ct)
    {
        if (db.Entry(job).State == EntityState.Detached)
        {
            db.IndexingJobs.Update(job);
        }

        await db.SaveChangesAsync(ct);
    }

    public Task<IndexingJob?> GetByIdAsync(long id, CancellationToken ct) =>
        db.IndexingJobs.FirstOrDefaultAsync(x => x.Id == id, ct);

    public Task<bool> HasActiveJobAsync(long productImageId, CancellationToken ct) =>
        db.IndexingJobs.AnyAsync(x => x.ProductImageId == productImageId
            && (x.Status == IndexingJobStatus.Pending || x.Status == IndexingJobStatus.Processing), ct);

    public async Task<IndexingJob?> TryClaimNextAsync(DateTime now, TimeSpan lease, CancellationToken ct)
    {
        var leaseEnd = (DateTime?)now.Add(lease);

        for (var attempt = 0; attempt < MaxClaimAttempts; attempt++)
        {
            var candidateId = await db.IndexingJobs.AsNoTracking()
                .Where(j => j.Status == IndexingJobStatus.Pending && j.NextAttemptAt <= now)
                .OrderBy(j => j.NextAttemptAt).ThenBy(j => j.Id)
                .Select(j => (long?)j.Id)
                .FirstOrDefaultAsync(ct);

            if (candidateId is null)
            {
                return null;
            }

            var id = candidateId.Value;

            // Single conditional UPDATE: if another worker won the race, 0 rows are affected and we try the next job.
            var affected = await db.IndexingJobs
                .Where(j => j.Id == id && j.Status == IndexingJobStatus.Pending)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(j => j.Status, IndexingJobStatus.Processing)
                    .SetProperty(j => j.LeaseExpiresAt, leaseEnd)
                    .SetProperty(j => j.AttemptCount, j => j.AttemptCount + 1)
                    .SetProperty(j => j.UpdatedAt, now), ct);

            if (affected == 1)
            {
                var job = await db.IndexingJobs.FirstAsync(j => j.Id == id, ct);
                await db.Entry(job).ReloadAsync(ct); // ExecuteUpdate bypasses the change tracker
                return job;
            }
        }

        return null;
    }

    public async Task<IReadOnlyList<IndexingJob>> GetExpiredProcessingAsync(DateTime now, CancellationToken ct) =>
        await db.IndexingJobs
            .Where(j => j.Status == IndexingJobStatus.Processing && j.LeaseExpiresAt != null && j.LeaseExpiresAt <= now)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<IndexingJobStatus, int>> CountByStatusAsync(CancellationToken ct) =>
        await db.IndexingJobs.AsNoTracking()
            .GroupBy(j => j.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Status, x => x.Count, ct);

    public async Task<IReadOnlyList<IndexingJobDto>> GetRecentFailedAsync(int take, CancellationToken ct) =>
        await (from j in db.IndexingJobs.AsNoTracking()
               where j.Status == IndexingJobStatus.Failed
               join i in db.ProductImages.AsNoTracking() on j.ProductImageId equals i.Id
               orderby j.UpdatedAt descending, j.Id descending
               select new IndexingJobDto(j.Id, j.ProductImageId, i.ProductId, j.JobType, j.Status, j.AttemptCount, j.LastError, j.UpdatedAt))
            .Take(take)
            .ToListAsync(ct);

    public async Task<IReadOnlyDictionary<long, IndexingJobDto>> GetLatestByImageIdsAsync(IReadOnlyCollection<long> imageIds, CancellationToken ct)
    {
        var ids = imageIds.ToList();
        var rows = await (from j in db.IndexingJobs.AsNoTracking()
                          where ids.Contains(j.ProductImageId)
                          join i in db.ProductImages.AsNoTracking() on j.ProductImageId equals i.Id
                          orderby j.Id descending
                          select new IndexingJobDto(j.Id, j.ProductImageId, i.ProductId, j.JobType, j.Status, j.AttemptCount, j.LastError, j.UpdatedAt))
            .ToListAsync(ct);

        return rows.GroupBy(r => r.ProductImageId).ToDictionary(g => g.Key, g => g.First());
    }
}
