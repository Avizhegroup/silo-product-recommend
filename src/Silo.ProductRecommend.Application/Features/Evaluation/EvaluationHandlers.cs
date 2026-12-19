using System.Text.Json;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Application.Features.Evaluation;

public static class EvaluationStrategies
{
    public const string RetrievalOnly = "RetrievalOnly";
    public const string Full = "Full";

    public static bool IsValid(string? s) => s is RetrievalOnly or Full;
}

public sealed record CreateEvaluationCaseCommand(
    string Name,
    string QueryText,
    RecommendationFilters Filters,
    IReadOnlyList<long> ExpectedProductIds,
    string RequestedBy) : ICommand<long>;

public sealed class CreateEvaluationCaseHandler(IEvaluationRepository repository, IAuditService audit, TimeProvider clock)
    : ICommandHandler<CreateEvaluationCaseCommand, long>
{
    public async Task<long> HandleAsync(CreateEvaluationCaseCommand cmd, CancellationToken ct)
    {
        var name = cmd.Name?.Trim();
        var query = cmd.QueryText?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200)
            throw new RequestValidationException("Case name is required (max 200 characters).");
        if (string.IsNullOrEmpty(query) || query.Length > RecommendationRequest.MaxQueryLength)
            throw new RequestValidationException("Case query is required (max 1000 characters).");

        var expected = (cmd.ExpectedProductIds ?? []).Distinct().ToList();
        if (expected.Count is 0 or > 100 || expected.Any(id => id <= 0))
            throw new RequestValidationException("Provide 1 to 100 positive expected product ids.");

        var filters = cmd.Filters ?? RecommendationFilters.None;
        if (filters.MinPrice is < 0 || filters.MaxPrice is < 0 || (filters.MinPrice is { } lo && filters.MaxPrice is { } hi && lo > hi))
            throw new RequestValidationException("Case price filters are invalid.");

        var entity = new EvaluationCase
        {
            Name = name,
            QueryText = query,
            FiltersJson = JsonSerializer.Serialize(filters, RecommendationJson.Options),
            ExpectedProductIdsJson = JsonSerializer.Serialize(expected),
            CreatedBy = cmd.RequestedBy,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        };
        await repository.AddCaseAsync(entity, ct);
        await audit.WriteAsync(cmd.RequestedBy, "CreateEvaluationCase", "EvaluationCase", entity.Id.ToString(), name, ct);
        return entity.Id;
    }
}

public sealed record SetEvaluationCaseActiveCommand(long CaseId, bool IsActive, string RequestedBy) : ICommand<bool>;

public sealed class SetEvaluationCaseActiveHandler(IEvaluationRepository repository, IAuditService audit)
    : ICommandHandler<SetEvaluationCaseActiveCommand, bool>
{
    public async Task<bool> HandleAsync(SetEvaluationCaseActiveCommand cmd, CancellationToken ct)
    {
        var entity = await repository.GetCaseAsync(cmd.CaseId, ct);
        if (entity is null) return false;

        entity.IsActive = cmd.IsActive;
        await repository.UpdateCaseAsync(entity, ct);
        await audit.WriteAsync(cmd.RequestedBy, cmd.IsActive ? "ActivateEvaluationCase" : "DeactivateEvaluationCase",
            "EvaluationCase", cmd.CaseId.ToString(), null, ct);
        return true;
    }
}

public sealed record ListEvaluationCasesQuery(int Take = 200) : IQuery<IReadOnlyList<EvaluationCaseDto>>;

public sealed class ListEvaluationCasesHandler(IEvaluationRepository repository)
    : IQueryHandler<ListEvaluationCasesQuery, IReadOnlyList<EvaluationCaseDto>>
{
    public async Task<IReadOnlyList<EvaluationCaseDto>> HandleAsync(ListEvaluationCasesQuery query, CancellationToken ct) =>
        (await repository.GetCasesAsync(activeOnly: false, Math.Clamp(query.Take, 1, 500), ct)).Select(ToDto).ToList();

    internal static EvaluationCaseDto ToDto(EvaluationCase c) => new(
        c.Id, c.Name, c.QueryText, ReadFilters(c), ReadExpected(c), c.IsActive, c.CreatedAt);

    internal static RecommendationFilters ReadFilters(EvaluationCase c) =>
        string.IsNullOrWhiteSpace(c.FiltersJson)
            ? RecommendationFilters.None
            : JsonSerializer.Deserialize<RecommendationFilters>(c.FiltersJson, RecommendationJson.Options) ?? RecommendationFilters.None;

    internal static IReadOnlyList<long> ReadExpected(EvaluationCase c) =>
        JsonSerializer.Deserialize<List<long>>(c.ExpectedProductIdsJson) ?? [];
}

/// <summary>
/// Runs every active case through the real pipeline and stores precision/recall/nDCG, constraint violations and latency
/// so retrieval quality can be compared before and after any change (model, prompt, thresholds).
/// </summary>
public sealed record RunEvaluationCommand(string Strategy, int K, string RequestedBy) : ICommand<EvaluationRunDto>;

public sealed class RunEvaluationHandler(
    IEvaluationRepository repository,
    RecommendationPipeline pipeline,
    IndexingSettings indexing,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<RunEvaluationCommand, EvaluationRunDto>
{
    public const int MaxCasesPerRun = 200;

    public async Task<EvaluationRunDto> HandleAsync(RunEvaluationCommand cmd, CancellationToken ct)
    {
        if (!EvaluationStrategies.IsValid(cmd.Strategy))
            throw new RequestValidationException("Strategy must be RetrievalOnly or Full.");
        if (cmd.K is < 1 or > 50)
            throw new RequestValidationException("K must be between 1 and 50.");

        var cases = await repository.GetCasesAsync(activeOnly: true, MaxCasesPerRun, ct);
        if (cases.Count == 0)
            throw new RequestValidationException("There are no active evaluation cases.");

        var run = new EvaluationRun
        {
            Strategy = cmd.Strategy,
            ModelId = indexing.ModelId,
            ModelVersion = indexing.ModelVersion,
            K = cmd.K,
            CaseCount = cases.Count,
            StartedBy = cmd.RequestedBy,
            StartedAt = clock.GetUtcNow().UtcDateTime
        };
        await repository.AddRunAsync(run, ct);

        var results = new List<EvaluationCaseResult>();
        int returned = 0, violations = 0;
        var latencies = new List<int>();

        foreach (var c in cases)
        {
            var relevant = ListEvaluationCasesHandler.ReadExpected(c).ToHashSet();
            var filters = ListEvaluationCasesHandler.ReadFilters(c);
            var result = new EvaluationCaseResult { EvaluationRunId = run.Id, EvaluationCaseId = c.Id };

            try
            {
                var outcome = await pipeline.ExecuteAsync(
                    new PipelineInput(c.QueryText, null, null, filters, 1, cmd.K, UseLlm: cmd.Strategy == EvaluationStrategies.Full), ct);

                var ids = outcome.Products.Select(p => p.ProductId).ToList();
                // The pipeline's own merged filters are NOT used here: the case's explicit filters are the contract.
                var caseViolations = outcome.Products.Count(p => !filters.IsSatisfiedBy(p.Price, p.Currency, p.InStock, p.Brand));

                result.ReturnedProductIdsJson = JsonSerializer.Serialize(ids);
                result.Recall = RankingMetrics.RecallAtK(relevant, ids, cmd.K);
                result.Precision = RankingMetrics.PrecisionAtK(relevant, ids, cmd.K);
                result.Ndcg = RankingMetrics.NdcgAtK(relevant, ids, cmd.K);
                result.ConstraintViolations = caseViolations;
                result.LatencyMs = outcome.Timings.TotalMs;

                returned += ids.Count;
                violations += caseViolations;
                latencies.Add(outcome.Timings.TotalMs);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                result.Error = $"{ex.GetType().Name}";
            }

            results.Add(result);
        }

        var scored = results.Where(r => r.Error is null).ToList();
        run.Recall = scored.Count == 0 ? 0 : scored.Average(r => r.Recall);
        run.Precision = scored.Count == 0 ? 0 : scored.Average(r => r.Precision);
        run.Ndcg = scored.Count == 0 ? 0 : scored.Average(r => r.Ndcg);
        run.ConstraintViolationRate = returned == 0 ? 0 : (double)violations / returned;
        run.AverageLatencyMs = latencies.Count == 0 ? 0 : latencies.Average();
        run.P95LatencyMs = RankingMetrics.Percentile(latencies, 95);
        run.CompletedAt = clock.GetUtcNow().UtcDateTime;

        await repository.AddCaseResultsAsync(results, ct);
        await repository.UpdateRunAsync(run, ct);
        await audit.WriteAsync(cmd.RequestedBy, "RunEvaluation", "EvaluationRun", run.Id.ToString(),
            $"strategy={cmd.Strategy}; k={cmd.K}; cases={cases.Count}", ct);

        return ListEvaluationRunsHandler.ToDto(run);
    }
}

public sealed record ListEvaluationRunsQuery(int Take = 20) : IQuery<IReadOnlyList<EvaluationRunDto>>;

public sealed class ListEvaluationRunsHandler(IEvaluationRepository repository)
    : IQueryHandler<ListEvaluationRunsQuery, IReadOnlyList<EvaluationRunDto>>
{
    public async Task<IReadOnlyList<EvaluationRunDto>> HandleAsync(ListEvaluationRunsQuery query, CancellationToken ct) =>
        (await repository.GetRecentRunsAsync(Math.Clamp(query.Take, 1, 100), ct)).Select(ToDto).ToList();

    internal static EvaluationRunDto ToDto(EvaluationRun r) => new(
        r.Id, r.Strategy, r.ModelId, r.ModelVersion, r.K, r.CaseCount, r.Recall, r.Precision, r.Ndcg,
        r.ConstraintViolationRate, r.AverageLatencyMs, r.P95LatencyMs, r.StartedBy, r.StartedAt, r.CompletedAt);
}
