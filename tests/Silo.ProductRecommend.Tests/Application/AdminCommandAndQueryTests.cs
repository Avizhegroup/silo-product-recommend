using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Features.Indexing.Queries;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class ReindexProductHandlerTests : TestBase
{
    [Fact]
    public async Task SkipsImagesThatAlreadyHaveAnActiveJob()
    {
        await RegisterAsync(path: "1001/a.jpg");
        await RegisterAsync(path: "1001/b.jpg", hash: Hash('b'));

        Assert.Equal(0, await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin")));
        Assert.Equal(2, await Db.IndexingJobs.CountAsync());
    }

    [Fact]
    public async Task EnqueuesOneJobPerActiveImage_AndWritesAuditEntry()
    {
        await RegisterAsync(path: "1001/a.jpg");
        await RegisterAsync(path: "1001/b.jpg", hash: Hash('b'));
        await RegisterAsync(productId: 2002, path: "2002/c.jpg", hash: Hash('c'));
        PutFile("1001/a.jpg"); PutFile("1001/b.jpg"); PutFile("2002/c.jpg");
        for (var i = 0; i < 3; i++) await ProcessAsync();

        var count = await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin"));

        Assert.Equal(2, count);
        Assert.Equal(2, await Db.IndexingJobs.CountAsync(j => j.JobType == IndexingJobType.Reindex && j.Status == IndexingJobStatus.Pending));
        var audit = await Db.AuditLogs.AsNoTracking().SingleAsync();
        Assert.Equal("admin", audit.UserName);
        Assert.Equal("ReindexProduct", audit.Action);
        Assert.Equal("1001", audit.EntityId);
    }

    [Fact]
    public async Task InactiveImagesAreIgnored()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();
        var image = await Db.ProductImages.SingleAsync();
        image.Deactivate(Clock.UtcNow);
        await Db.SaveChangesAsync();

        Assert.Equal(0, await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin")));
    }

    [Fact]
    public async Task InvalidProductId_IsRejected() =>
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(new ReindexProductCommand(0, "admin")));
}

public class ReindexOutdatedImagesHandlerTests : TestBase
{
    [Fact]
    public async Task ImagesWithCurrentModelVectors_AreNotReindexed()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();

        Assert.Equal(0, await Dispatcher.SendAsync(new ReindexOutdatedImagesCommand("admin")));
    }

    [Fact]
    public async Task ModelVersionChange_QueuesEveryIndexedImage()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();

        Settings.ModelVersion = "v2";

        Assert.Equal(1, await Dispatcher.SendAsync(new ReindexOutdatedImagesCommand("admin")));
        Assert.Equal("ReindexOutdatedImages", (await Db.AuditLogs.AsNoTracking().SingleAsync()).Action);
    }

    [Fact]
    public async Task ImagesAlreadyQueued_AreNotQueuedTwice()
    {
        await RegisterAsync(); // has a pending job, no vectors yet
        Assert.Equal(0, await Dispatcher.SendAsync(new ReindexOutdatedImagesCommand("admin")));
        Assert.Equal(1, await Db.IndexingJobs.CountAsync());
    }
}

public class RetryFailedJobHandlerTests : TestBase
{
    private async Task<long> CreateFailedJobAsync()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.ExceptionToThrow = new EmbeddingProviderException("bad", isTransient: false);
        var result = await ProcessAsync();
        Embeddings.ExceptionToThrow = null;
        return result.JobId!.Value;
    }

    [Fact]
    public async Task FailedJob_IsRequeuedWithFreshAttempts_AndAudited()
    {
        var jobId = await CreateFailedJobAsync();

        Assert.True(await Dispatcher.SendAsync(new RetryFailedJobCommand(jobId, "admin")));

        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Equal(0, job.AttemptCount);
        Assert.Equal("RetryIndexingJob", (await Db.AuditLogs.AsNoTracking().SingleAsync()).Action);
        Assert.Equal(ProcessJobOutcome.Completed, (await ProcessAsync()).Outcome);
    }

    [Fact]
    public async Task NonFailedOrUnknownJob_ReturnsFalse()
    {
        var jobId = await CreateFailedJobAsync();
        await Dispatcher.SendAsync(new RetryFailedJobCommand(jobId, "admin"));

        Assert.False(await Dispatcher.SendAsync(new RetryFailedJobCommand(jobId, "admin"))); // now Pending
        Assert.False(await Dispatcher.SendAsync(new RetryFailedJobCommand(9999, "admin")));
        Assert.Equal(1, await Db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task DoesNotCreateSecondActiveJobForTheSameImage()
    {
        var failedId = await CreateFailedJobAsync();
        await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin")); // a new active job exists now

        Assert.False(await Dispatcher.SendAsync(new RetryFailedJobCommand(failedId, "admin")));
    }
}

public class IndexingQueryTests : TestBase
{
    private async Task SeedMixedStateAsync()
    {
        await RegisterAsync(path: "1001/a.jpg");
        await RegisterAsync(path: "1001/b.jpg", hash: Hash('b'));
        PutFile("1001/a.jpg"); // b.jpg is missing -> permanent failure
        await ProcessAsync();
        await ProcessAsync();
    }

    [Fact]
    public async Task Overview_CountsJobsImagesAndFailures()
    {
        await SeedMixedStateAsync();

        var overview = await Dispatcher.QueryAsync(new GetIndexingOverviewQuery());

        Assert.Equal(2, overview.ActiveImages);
        Assert.Equal(1, overview.IndexedImages);
        Assert.Equal(0, overview.PendingJobs);
        Assert.Equal(0, overview.ProcessingJobs);
        Assert.Equal(1, overview.CompletedJobs);
        Assert.Equal(1, overview.FailedJobs);
        Assert.Equal("test-model", overview.ModelId);
        var failure = Assert.Single(overview.RecentFailures);
        Assert.Equal(1001, failure.ProductId);
        Assert.Contains("not found", failure.LastError);
    }

    [Fact]
    public async Task Overview_OnEmptyDatabase_IsAllZero()
    {
        var overview = await Dispatcher.QueryAsync(new GetIndexingOverviewQuery());

        Assert.Equal(0, overview.ActiveImages + overview.PendingJobs + overview.FailedJobs + overview.IndexedImages);
        Assert.Empty(overview.RecentFailures);
    }

    [Fact]
    public async Task ProductStatus_ListsEveryImageWithItsIndexState()
    {
        await SeedMixedStateAsync();

        var status = await Dispatcher.QueryAsync(new GetProductIndexingStatusQuery(1001));

        Assert.Equal(new[] { "1001/a.jpg", "1001/b.jpg" }, status.Images.Select(i => i.RelativePath));
        var a = status.Images[0];
        Assert.Equal(2, a.EmbeddingCount);
        Assert.Equal("test-model", a.ModelId);
        Assert.Equal(IndexingJobStatus.Completed, a.LatestJobStatus);
        var b = status.Images[1];
        Assert.Equal(0, b.EmbeddingCount);
        Assert.Null(b.ModelId);
        Assert.Equal(IndexingJobStatus.Failed, b.LatestJobStatus);
        Assert.NotNull(b.LastError);
    }

    [Fact]
    public async Task ProductStatus_UnknownProduct_IsEmpty() =>
        Assert.Empty((await Dispatcher.QueryAsync(new GetProductIndexingStatusQuery(424242))).Images);

    [Fact]
    public async Task ProductStatus_InvalidId_IsRejected() =>
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.QueryAsync(new GetProductIndexingStatusQuery(0)));

    [Fact]
    public async Task Queries_DoNotMutateState()
    {
        await SeedMixedStateAsync();
        var before = await Db.IndexingJobs.AsNoTracking().OrderBy(j => j.Id).Select(j => new { j.Status, j.UpdatedAt }).ToListAsync();

        await Dispatcher.QueryAsync(new GetIndexingOverviewQuery());
        await Dispatcher.QueryAsync(new GetProductIndexingStatusQuery(1001));

        var after = await Db.IndexingJobs.AsNoTracking().OrderBy(j => j.Id).Select(j => new { j.Status, j.UpdatedAt }).ToListAsync();
        Assert.Equal(before, after);
    }
}
