using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Application.Interfaces;

public sealed record VectorHit(long ProductImageId, long ProductId, int ChunkIndex, float Score);

/// <summary>
/// Nearest-neighbour search over stored image embeddings. Only vectors of the given model id AND version are
/// compared (never mix vector spaces). The query vector must be L2-normalised, so the dot product is the cosine.
/// </summary>
public interface IVectorSearchRepository
{
    Task<IReadOnlyList<VectorHit>> SearchAsync(float[] queryVector, string modelId, string modelVersion, int top, CancellationToken ct);
}

/// <summary>Applies the hard constraints in the database and returns authoritative facts for the survivors.</summary>
public interface ICatalogRepository
{
    Task<IReadOnlyList<CatalogProductInfo>> GetAllowedAsync(
        IReadOnlyCollection<long> productIds, RecommendationFilters filters, CancellationToken ct);
}

/// <summary>LLM step 1: structured understanding of the request (MAF agent behind this port).</summary>
public interface IRequirementsExtractor
{
    Task<SearchRequirements> ExtractAsync(RequirementsRequest request, CancellationToken ct);
}

/// <summary>LLM step 2: re-rank and explain a small shortlist (MAF agent behind this port).</summary>
public interface ICandidateReranker
{
    Task<RerankResult> RerankAsync(RerankRequest request, CancellationToken ct);
}

public sealed record RecommendationLatencySample(int TotalMs, int EmbeddingMs, int LlmMs, bool Degraded, bool UsedRerank);

public interface IRecommendationRepository
{
    Task AddAsync(RecommendationRequest request, CancellationToken ct);
    Task<RecommendationRequest?> GetByPublicIdAsync(Guid publicId, CancellationToken ct);
    Task<IReadOnlyList<RecommendationRequest>> GetRecentAsync(int take, CancellationToken ct);
    Task<IReadOnlyList<RecommendationLatencySample>> GetSamplesSinceAsync(DateTime sinceUtc, CancellationToken ct);
}

public interface IEvaluationRepository
{
    Task AddCaseAsync(EvaluationCase evaluationCase, CancellationToken ct);
    Task<EvaluationCase?> GetCaseAsync(long id, CancellationToken ct);
    Task UpdateCaseAsync(EvaluationCase evaluationCase, CancellationToken ct);
    Task<IReadOnlyList<EvaluationCase>> GetCasesAsync(bool activeOnly, int take, CancellationToken ct);

    Task AddRunAsync(EvaluationRun run, CancellationToken ct);
    Task UpdateRunAsync(EvaluationRun run, CancellationToken ct);
    Task AddCaseResultsAsync(IReadOnlyList<EvaluationCaseResult> results, CancellationToken ct);
    Task<IReadOnlyList<EvaluationRun>> GetRecentRunsAsync(int take, CancellationToken ct);
}
