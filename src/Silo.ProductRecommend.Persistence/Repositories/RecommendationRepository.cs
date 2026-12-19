using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Repositories;

public sealed class RecommendationRepository(ApplicationDbContext db) : IRecommendationRepository
{
    public async Task AddAsync(RecommendationRequest request, CancellationToken ct)
    {
        db.RecommendationRequests.Add(request);
        await db.SaveChangesAsync(ct);
    }

    public Task<RecommendationRequest?> GetByPublicIdAsync(Guid publicId, CancellationToken ct) =>
        db.RecommendationRequests.AsNoTracking().FirstOrDefaultAsync(x => x.PublicId == publicId, ct);

    public async Task<IReadOnlyList<RecommendationRequest>> GetRecentAsync(int take, CancellationToken ct) =>
        await db.RecommendationRequests.AsNoTracking().OrderByDescending(x => x.Id).Take(take).ToListAsync(ct);

    public async Task<IReadOnlyList<RecommendationLatencySample>> GetSamplesSinceAsync(DateTime sinceUtc, CancellationToken ct) =>
        await db.RecommendationRequests.AsNoTracking()
            .Where(x => x.CreatedAt >= sinceUtc)
            .Select(x => new RecommendationLatencySample(x.TotalMs, x.EmbeddingMs, x.LlmMs, x.Degraded, x.UsedRerank))
            .ToListAsync(ct);
}

public sealed class EvaluationRepository(ApplicationDbContext db) : IEvaluationRepository
{
    public async Task AddCaseAsync(EvaluationCase evaluationCase, CancellationToken ct)
    {
        db.EvaluationCases.Add(evaluationCase);
        await db.SaveChangesAsync(ct);
    }

    public Task<EvaluationCase?> GetCaseAsync(long id, CancellationToken ct) =>
        db.EvaluationCases.FirstOrDefaultAsync(x => x.Id == id, ct);

    public async Task UpdateCaseAsync(EvaluationCase evaluationCase, CancellationToken ct)
    {
        if (db.Entry(evaluationCase).State == EntityState.Detached) db.EvaluationCases.Update(evaluationCase);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<EvaluationCase>> GetCasesAsync(bool activeOnly, int take, CancellationToken ct) =>
        await db.EvaluationCases.AsNoTracking()
            .Where(x => !activeOnly || x.IsActive)
            .OrderBy(x => x.Id)
            .Take(take)
            .ToListAsync(ct);

    public async Task AddRunAsync(EvaluationRun run, CancellationToken ct)
    {
        db.EvaluationRuns.Add(run);
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateRunAsync(EvaluationRun run, CancellationToken ct)
    {
        if (db.Entry(run).State == EntityState.Detached) db.EvaluationRuns.Update(run);
        await db.SaveChangesAsync(ct);
    }

    public async Task AddCaseResultsAsync(IReadOnlyList<EvaluationCaseResult> results, CancellationToken ct)
    {
        db.EvaluationCaseResults.AddRange(results);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<EvaluationRun>> GetRecentRunsAsync(int take, CancellationToken ct) =>
        await db.EvaluationRuns.AsNoTracking().OrderByDescending(x => x.Id).Take(take).ToListAsync(ct);
}
