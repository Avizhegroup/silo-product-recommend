using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Silo.ProductRecommend.Application.Services;

/// <summary>
/// OpenTelemetry-compatible instruments (System.Diagnostics.Metrics). Nothing is exported until the host adds an
/// exporter for the meter named <see cref="MeterName"/>; recording is essentially free without a listener.
/// </summary>
public static class RecommendationMetrics
{
    public const string MeterName = "Silo.ProductRecommend";

    public static readonly ActivitySource ActivitySource = new(MeterName);
    private static readonly Meter Meter = new(MeterName, "1.0");

    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("recommendation.requests");
    private static readonly Counter<long> Failures = Meter.CreateCounter<long>("recommendation.failures");
    private static readonly Counter<long> Degraded = Meter.CreateCounter<long>("recommendation.degraded");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("recommendation.duration", "ms");
    private static readonly Counter<long> IndexingJobs = Meter.CreateCounter<long>("indexing.jobs");

    public static void RecordRequest(string mode, int totalMs, bool degraded, bool usedRerank)
    {
        var modeTag = new KeyValuePair<string, object?>("mode", mode);
        Requests.Add(1, modeTag, new KeyValuePair<string, object?>("rerank", usedRerank));
        Duration.Record(totalMs, modeTag);
        if (degraded) Degraded.Add(1, modeTag);
    }

    public static void RecordFailure(string reason) =>
        Failures.Add(1, new KeyValuePair<string, object?>("reason", reason));

    public static void RecordIndexingJob(string outcome) =>
        IndexingJobs.Add(1, new KeyValuePair<string, object?>("outcome", outcome));
}
