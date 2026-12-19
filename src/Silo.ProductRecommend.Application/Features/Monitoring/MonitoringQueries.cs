using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Features.Recommendations;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Application.Features.Monitoring;

public sealed record GetMonitoringSummaryQuery(int Hours = 24, int RecentCount = 20) : IQuery<MonitoringSummaryDto>;

public sealed class GetMonitoringSummaryHandler(IRecommendationRepository history, TimeProvider clock)
    : IQueryHandler<GetMonitoringSummaryQuery, MonitoringSummaryDto>
{
    public async Task<MonitoringSummaryDto> HandleAsync(GetMonitoringSummaryQuery query, CancellationToken ct)
    {
        var hours = Math.Clamp(query.Hours, 1, 24 * 30);
        var since = clock.GetUtcNow().UtcDateTime.AddHours(-hours);
        var samples = await history.GetSamplesSinceAsync(since, ct);
        var recent = await history.GetRecentAsync(Math.Clamp(query.RecentCount, 1, 100), ct);

        var totals = samples.Select(s => s.TotalMs).ToList();
        return new MonitoringSummaryDto(
            WindowHours: hours,
            Requests: samples.Count,
            DegradedRequests: samples.Count(s => s.Degraded),
            P50Ms: RankingMetrics.Percentile(totals, 50),
            P95Ms: RankingMetrics.Percentile(totals, 95),
            AverageEmbeddingMs: samples.Count == 0 ? 0 : Math.Round(samples.Average(s => s.EmbeddingMs), 1),
            AverageLlmMs: samples.Count == 0 ? 0 : Math.Round(samples.Average(s => s.LlmMs), 1),
            Recent: recent.Select(r => new RecentRecommendationDto(
                RecommendationIds.Format(r.PublicId), r.RequestedBy, r.QueryText, r.Mode.ToString(),
                r.ResultCount, r.TotalMs, r.Degraded, r.UsedRerank, r.CreatedAt)).ToList());
    }
}
