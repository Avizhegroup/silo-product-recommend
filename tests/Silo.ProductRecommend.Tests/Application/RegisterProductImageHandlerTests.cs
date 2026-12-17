using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class RegisterProductImageHandlerTests : TestBase
{
    [Fact]
    public async Task NewImage_IsStored_AndInitialJobIsQueued()
    {
        var result = await RegisterAsync();

        Assert.Equal(RegisterImageOutcome.Created, result.Outcome);
        Assert.NotNull(result.JobId);

        var image = await Db.ProductImages.SingleAsync();
        Assert.Equal(1001, image.ProductId);
        Assert.Equal("1001/a.jpg", image.RelativePath);
        Assert.True(image.IsActive);
        Assert.NotEqual(Guid.Empty, image.PublicId);

        var job = await Db.IndexingJobs.SingleAsync();
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Equal(IndexingJobType.Initial, job.JobType);
        Assert.Equal(Clock.UtcNow, job.NextAttemptAt);
    }

    [Fact]
    public async Task Hash_IsStoredLowerCase()
    {
        await RegisterAsync(hash: new string('A', 64));
        Assert.Equal(new string('a', 64), (await Db.ProductImages.SingleAsync()).ContentHash);
    }

    [Fact]
    public async Task SameContent_IsUnchanged_AndNoJobIsCreated()
    {
        await RegisterAsync();
        var second = await RegisterAsync();

        Assert.Equal(RegisterImageOutcome.Unchanged, second.Outcome);
        Assert.Null(second.JobId);
        Assert.Equal(1, await Db.IndexingJobs.CountAsync());
        Assert.Equal(1, await Db.ProductImages.CountAsync());
    }

    [Fact]
    public async Task ChangedContent_UpdatesImage_AndQueuesReindex_AfterPreviousJobFinished()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();

        var changed = await RegisterAsync(hash: Hash('b'));

        Assert.Equal(RegisterImageOutcome.Updated, changed.Outcome);
        Assert.NotNull(changed.JobId);
        Assert.Equal(Hash('b'), (await Db.ProductImages.SingleAsync()).ContentHash);
        Assert.Equal(1, await Db.IndexingJobs.CountAsync(j => j.JobType == IndexingJobType.Reindex));
    }

    [Fact]
    public async Task ChangedContent_WhileJobStillActive_DoesNotCreateSecondActiveJob()
    {
        await RegisterAsync();
        var changed = await RegisterAsync(hash: Hash('b'));

        Assert.Equal(RegisterImageOutcome.Updated, changed.Outcome);
        Assert.Null(changed.JobId);
        Assert.Equal(1, await Db.IndexingJobs.CountAsync());
    }

    [Fact]
    public async Task InactiveImage_IsReactivated_AndReindexed()
    {
        await RegisterAsync();
        var image = await Db.ProductImages.SingleAsync();
        image.Deactivate(Clock.UtcNow);
        await Db.SaveChangesAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync(); // job for an inactive image fails permanently

        var result = await RegisterAsync();

        Assert.Equal(RegisterImageOutcome.Updated, result.Outcome);
        Assert.True((await Db.ProductImages.SingleAsync()).IsActive);
    }

    [Fact]
    public async Task SamePathForDifferentProducts_AreIndependent()
    {
        await RegisterAsync(productId: 1, path: "x/a.jpg");
        await RegisterAsync(productId: 2, path: "x/a.jpg");
        Assert.Equal(2, await Db.ProductImages.CountAsync());
    }

    [Theory]
    [InlineData(0, "a.jpg", "image/jpeg", 10, 10, 'a')]
    [InlineData(1, "../a.jpg", "image/jpeg", 10, 10, 'a')]
    [InlineData(1, "a.jpg", "image/gif", 10, 10, 'a')]
    [InlineData(1, "a.jpg", "text/html", 10, 10, 'a')]
    [InlineData(1, "a.jpg", "image/jpeg", 0, 10, 'a')]
    [InlineData(1, "a.jpg", "image/jpeg", 10, 20001, 'a')]
    public async Task InvalidInput_IsRejected_AndNothingIsWritten(long productId, string path, string mime, int w, int h, char hashChar)
    {
        var command = new RegisterProductImageCommand(productId, path, "a.jpg", mime, w, h, Hash(hashChar));
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(command));
        Assert.Equal(0, await Db.ProductImages.CountAsync());
    }

    [Fact]
    public async Task MalformedHash_IsRejected()
    {
        var command = new RegisterProductImageCommand(1, "a.jpg", "a.jpg", "image/jpeg", 10, 10, "not-a-hash");
        await Assert.ThrowsAsync<RequestValidationException>(() => Dispatcher.SendAsync(command));
    }
}
