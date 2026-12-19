using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Evaluation;
using Silo.ProductRecommend.Application.Features.Monitoring;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class MonitoringTests : TestBase
{
    [Fact]
    public async Task EmptyHistory_IsAllZero()
    {
        var summary = await Dispatcher.QueryAsync(new GetMonitoringSummaryQuery());

        Assert.Equal(0, summary.Requests + summary.DegradedRequests + summary.P50Ms + summary.P95Ms);
        Assert.Empty(summary.Recent);
    }

    [Fact]
    public async Task CountsRequestsAndDegradedOnes_AndListsRecentFirst()
    {
        await SeedProductAsync(101, [1, 0, 0, 0]);
        await SeedProductAsync(102, [0, 1, 0, 0]);
        await RecommendAsync(text: "first", user: "alice");
        Extractor.Throw = true;
        await RecommendAsync(text: "second", user: "bob");

        var summary = await Dispatcher.QueryAsync(new GetMonitoringSummaryQuery());

        Assert.Equal(2, summary.Requests);
        Assert.Equal(1, summary.DegradedRequests);
        Assert.Equal(new[] { "second", "first" }, summary.Recent.Select(r => r.QueryText));
        Assert.StartsWith("rec-", summary.Recent[0].QueryId);
        Assert.Equal("TextOnly", summary.Recent[0].Mode);
    }

    [Fact]
    public async Task RequestsOutsideTheWindow_AreNotCounted()
    {
        await SeedProductAsync(101, [1, 0, 0, 0]);
        await RecommendAsync();
        Clock.Advance(TimeSpan.FromHours(30));

        var summary = await Dispatcher.QueryAsync(new GetMonitoringSummaryQuery(Hours: 24));

        Assert.Equal(0, summary.Requests);
        Assert.Single(summary.Recent); // "recent" is not time-windowed
    }
}

public class EvaluationTests : TestBase
{
    public EvaluationTests()
    {
        SeedAsync().GetAwaiter().GetResult();
    }

    private async Task SeedAsync()
    {
        await SeedProductAsync(101, [1, 0, 0, 0], price: 101_000);
        await SeedProductAsync(102, [.8f, .6f, 0, 0], price: 102_000);
        await SeedProductAsync(103, [0, 1, 0, 0], price: 103_000);
    }

    private Task<long> CreateCaseAsync(string name = "c1", long[]? expected = null, RecommendationFilters? filters = null, string query = "shoes") =>
        Dispatcher.SendAsync(new CreateEvaluationCaseCommand(name, query, filters ?? RecommendationFilters.None, expected ?? [101L, 102L], "admin"));

    [Fact]
    public async Task CreateCase_StoresItAndAudits()
    {
        var id = await CreateCaseAsync(expected: [101L, 101L, 102L]);

        var cases = await Dispatcher.QueryAsync(new ListEvaluationCasesQuery());
        var c = Assert.Single(cases);
        Assert.Equal(id, c.Id);
        Assert.Equal(new long[] { 101, 102 }, c.ExpectedProductIds);
        Assert.True(c.IsActive);
        Assert.Equal("CreateEvaluationCase", (await Db.AuditLogs.AsNoTracking().SingleAsync()).Action);
    }

    [Fact]
    public async Task CreateCase_PersistsFilters()
    {
        await CreateCaseAsync(filters: new RecommendationFilters(MaxPrice: 102_000, ExcludedBrands: ["Bad"]));

        var c = Assert.Single(await Dispatcher.QueryAsync(new ListEvaluationCasesQuery()));
        Assert.Equal(102_000m, c.Filters.MaxPrice);
        Assert.Equal(new[] { "Bad" }, c.Filters.Excluded);
    }

    [Theory]
    [InlineData("", "q", 1)]
    [InlineData("n", "", 1)]
    [InlineData("n", "q", 0)]   // no expected product
    [InlineData("n", "q", -5)]  // non-positive id
    public async Task CreateCase_ValidatesInput(string name, string query, long expectedId)
    {
        long[] expected = expectedId == 0 ? [] : [expectedId];

        await Assert.ThrowsAsync<RequestValidationException>(() => CreateCaseAsync(name, expected, query: query));
        Assert.Empty(await Db.EvaluationCases.ToListAsync());
    }

    [Fact]
    public async Task SetActive_TogglesAndRejectsUnknownCases()
    {
        var id = await CreateCaseAsync();

        Assert.True(await Dispatcher.SendAsync(new SetEvaluationCaseActiveCommand(id, false, "admin")));
        Assert.False((await Dispatcher.QueryAsync(new ListEvaluationCasesQuery())).Single().IsActive);
        Assert.False(await Dispatcher.SendAsync(new SetEvaluationCaseActiveCommand(9999, true, "admin")));
    }

    [Fact]
    public async Task Run_ComputesMetrics_PersistsResults_AndAudits()
    {
        await CreateCaseAsync("both relevant", [101L, 102L]);          // retrieval returns 101,102,103 -> recall 1
        await CreateCaseAsync("one relevant", [103L, 999L]);           // 103 returned, 999 never exists -> recall 0.5

        var run = await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 10, "admin"));

        Assert.Equal(2, run.CaseCount);
        Assert.Equal(0.75, run.Recall, 6);
        Assert.Equal(0, run.ConstraintViolationRate);
        Assert.NotNull(run.CompletedAt);
        Assert.Equal("test-model", run.ModelId);

        var results = await Db.EvaluationCaseResults.AsNoTracking().OrderBy(r => r.EvaluationCaseId).ToListAsync();
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal(1.0, results[0].Recall, 6);
        Assert.Equal(0.5, results[1].Recall, 6);
        Assert.Equal("[101,102,103]", results[0].ReturnedProductIdsJson);
        Assert.Contains(await Db.AuditLogs.AsNoTracking().ToListAsync(), a => a.Action == "RunEvaluation");
        Assert.Equal(0, Extractor.Calls + Reranker.Calls); // RetrievalOnly never calls the LLM
    }

    [Fact]
    public async Task Run_RespectsEachCasesFilters()
    {
        await CreateCaseAsync("cheap only", [101L, 102L], new RecommendationFilters(MaxPrice: 102_000));

        var run = await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 10, "admin"));

        var result = await Db.EvaluationCaseResults.AsNoTracking().SingleAsync();
        Assert.Equal("[101,102]", result.ReturnedProductIdsJson);
        Assert.Equal(0, run.ConstraintViolationRate);
    }

    [Fact]
    public async Task FullStrategy_UsesTheLlmSteps()
    {
        await CreateCaseAsync();

        await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.Full, 10, "admin"));

        Assert.Equal(1, Extractor.Calls);
        Assert.Equal(1, Reranker.Calls);
    }

    [Fact]
    public async Task InactiveCases_AreSkipped_AndAFailingCaseDoesNotAbortTheRun()
    {
        var skipped = await CreateCaseAsync("skipped");
        await Dispatcher.SendAsync(new SetEvaluationCaseActiveCommand(skipped, false, "admin"));
        await CreateCaseAsync("ok");
        await CreateCaseAsync("also ok");
        Embeddings.OnText = text => text == "boom" ? throw new EmbeddingProviderException("down", true) : Dir(0, 1f, 0, 0, 0);
        await CreateCaseAsync("fails too", query: "boom");

        var run = await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 10, "admin"));

        Assert.Equal(3, run.CaseCount);
        var results = await Db.EvaluationCaseResults.AsNoTracking().OrderBy(r => r.Id).ToListAsync();
        Assert.Equal(1, results.Count(r => r.Error is not null));
        Assert.Equal("EmbeddingProviderException", results.Single(r => r.Error is not null).Error);
        Assert.True(run.Recall > 0); // averaged over the cases that could be scored only
    }

    [Fact]
    public async Task Run_RequiresActiveCases_ValidStrategyAndK()
    {
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 10, "admin")));

        await CreateCaseAsync();
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(new RunEvaluationCommand("Nope", 10, "admin")));
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 0, "admin")));
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 51, "admin")));
        Assert.Equal(0, await Db.EvaluationRuns.CountAsync());
    }

    [Fact]
    public async Task ListRuns_ReturnsNewestFirst()
    {
        await CreateCaseAsync();
        await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 5, "admin"));
        await Dispatcher.SendAsync(new RunEvaluationCommand(EvaluationStrategies.RetrievalOnly, 10, "admin"));

        var runs = await Dispatcher.QueryAsync(new ListEvaluationRunsQuery());

        Assert.Equal(new[] { 10, 5 }, runs.Select(r => r.K));
    }
}
