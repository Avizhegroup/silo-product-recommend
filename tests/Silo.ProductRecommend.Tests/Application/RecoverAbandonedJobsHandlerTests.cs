using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class RecoverAbandonedJobsHandlerTests : TestBase
{
    private Task<Silo.ProductRecommend.Domain.Entities.IndexingJob?> ClaimAsync() =>
        Services.GetRequiredService<IIndexingJobRepository>().TryClaimNextAsync(Clock.UtcNow, Settings.LeaseDuration, default);

    [Fact]
    public async Task ValidLease_IsLeftAlone()
    {
        await RegisterAsync();
        await ClaimAsync();
        Clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal(0, await Dispatcher.SendAsync(new RecoverAbandonedJobsCommand()));
        Assert.Equal(IndexingJobStatus.Processing, (await Db.IndexingJobs.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task ExpiredLease_ReturnsJobToQueue_AndItCanBeProcessed()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ClaimAsync(); // worker "crashes" here
        Clock.Advance(Settings.LeaseDuration + TimeSpan.FromSeconds(1));

        Assert.Equal(1, await Dispatcher.SendAsync(new RecoverAbandonedJobsCommand()));

        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Null(job.LeaseExpiresAt);
        Assert.Equal(ProcessJobOutcome.Completed, (await ProcessAsync()).Outcome);
    }

    [Fact]
    public async Task ExpiredLease_PastMaxAttempts_IsDeadLettered()
    {
        await RegisterAsync();
        var seeded = await Db.IndexingJobs.SingleAsync();
        seeded.AttemptCount = Settings.MaxAttempts - 1; // the claim below makes it MaxAttempts
        await Db.SaveChangesAsync();

        await ClaimAsync();
        Clock.Advance(Settings.LeaseDuration + TimeSpan.FromSeconds(1));
        await Dispatcher.SendAsync(new RecoverAbandonedJobsCommand());

        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Failed, job.Status);
        Assert.Contains("Lease expired", job.LastError);
    }
}
