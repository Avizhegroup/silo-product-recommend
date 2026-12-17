using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Tests.Domain;

public class IndexingJobTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc);

    private static IndexingJob Processing(int attempts = 1) => new()
    {
        Id = 1, ProductImageId = 1, Status = IndexingJobStatus.Processing, AttemptCount = attempts,
        LeaseExpiresAt = Now.AddMinutes(5)
    };

    [Fact]
    public void Create_StartsPendingAndDueImmediately()
    {
        var job = IndexingJob.Create(7, IndexingJobType.Initial, Now);
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Equal(Now, job.NextAttemptAt);
        Assert.True(job.IsActive);
    }

    [Fact]
    public void Complete_RequiresProcessing()
    {
        var job = IndexingJob.Create(1, IndexingJobType.Initial, Now);
        Assert.Throws<InvalidOperationException>(() => job.Complete(Now));
    }

    [Fact]
    public void Complete_ClearsLeaseAndError()
    {
        var job = Processing();
        job.LastError = "old";
        job.Complete(Now);
        Assert.Equal(IndexingJobStatus.Completed, job.Status);
        Assert.Null(job.LeaseExpiresAt);
        Assert.Null(job.LastError);
        Assert.False(job.IsActive);
    }

    [Fact]
    public void RegisterFailure_Transient_SchedulesRetry()
    {
        var job = Processing(attempts: 1);
        var status = job.RegisterFailure("temporary", isTransient: true, maxAttempts: 3, Now, TimeSpan.FromSeconds(30));
        Assert.Equal(IndexingJobStatus.Pending, status);
        Assert.Equal(Now.AddSeconds(30), job.NextAttemptAt);
        Assert.Equal("temporary", job.LastError);
    }

    [Fact]
    public void RegisterFailure_Permanent_DeadLettersImmediately()
    {
        var job = Processing(attempts: 1);
        Assert.Equal(IndexingJobStatus.Failed, job.RegisterFailure("bad", false, 3, Now, TimeSpan.Zero));
    }

    [Fact]
    public void RegisterFailure_AtMaxAttempts_DeadLetters()
    {
        var job = Processing(attempts: 3);
        Assert.Equal(IndexingJobStatus.Failed, job.RegisterFailure("temporary", true, 3, Now, TimeSpan.Zero));
    }

    [Fact]
    public void ReleaseExpiredLease_ValidLease_DoesNothing()
    {
        var job = Processing();
        Assert.False(job.ReleaseExpiredLease(Now, 3));
        Assert.Equal(IndexingJobStatus.Processing, job.Status);
    }

    [Fact]
    public void ReleaseExpiredLease_Expired_RequeuesOrDeadLetters()
    {
        var retry = Processing(attempts: 1);
        Assert.True(retry.ReleaseExpiredLease(Now.AddMinutes(10), 3));
        Assert.Equal(IndexingJobStatus.Pending, retry.Status);

        var exhausted = Processing(attempts: 3);
        Assert.True(exhausted.ReleaseExpiredLease(Now.AddMinutes(10), 3));
        Assert.Equal(IndexingJobStatus.Failed, exhausted.Status);
    }

    [Fact]
    public void Requeue_OnlyFailedJobs_ResetsAttempts()
    {
        var job = Processing(attempts: 3);
        Assert.Throws<InvalidOperationException>(() => job.Requeue(Now));

        job.RegisterFailure("x", false, 3, Now, TimeSpan.Zero);
        job.Requeue(Now);
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Equal(0, job.AttemptCount);
        Assert.Null(job.LastError);
    }

    [Fact]
    public void Sanitize_FlattensAndTruncates()
    {
        Assert.DoesNotContain('\n', IndexingJob.Sanitize("a\nb"));
        Assert.Equal(IndexingJob.MaxErrorLength, IndexingJob.Sanitize(new string('x', 2000)).Length);
        Assert.Equal("Unknown error.", IndexingJob.Sanitize("  "));
    }
}

public class ProductImageTests
{
    [Fact]
    public void UpdateContent_ReactivatesAndStampsTime()
    {
        var now = DateTime.UtcNow;
        var image = new ProductImage { IsActive = false };
        image.UpdateContent("a.jpg", new string('b', 64), "image/png", 10, 20, now);
        Assert.True(image.IsActive);
        Assert.Equal(now, image.UpdatedAt);
        Assert.True(image.HasSameContentAs(new string('B', 64)));
    }
}
