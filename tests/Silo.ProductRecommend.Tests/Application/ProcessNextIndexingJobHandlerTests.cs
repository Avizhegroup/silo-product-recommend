using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class ProcessNextIndexingJobHandlerTests : TestBase
{
    [Fact]
    public async Task NoJobs_ReturnsNoJobAvailable_WithoutCallingProvider()
    {
        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.NoJobAvailable, result.Outcome);
        Assert.Equal(0, Embeddings.ImageCalls);
    }

    [Fact]
    public async Task Success_StoresValidatedVectors_AndCompletesJob()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Completed, result.Outcome);
        Assert.Equal(2, result.EmbeddingCount);

        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Completed, job.Status);
        Assert.Equal(1, job.AttemptCount);
        Assert.Null(job.LeaseExpiresAt);

        var vectors = await Db.ProductImageEmbeddings.AsNoTracking().OrderBy(e => e.ChunkIndex).ToListAsync();
        Assert.Equal(2, vectors.Count);
        Assert.All(vectors, v =>
        {
            Assert.Equal("test-model", v.ModelId);
            Assert.Equal("v1", v.ModelVersion);
            Assert.Equal(4, v.Dimensions);
            Assert.Equal(1001, v.ProductId);
            Assert.Equal("L2", v.Normalization);
            Assert.Equal(Hash('a'), v.SourceContentHash);
        });
        Assert.Equal(new[] { 1f, 1f, 1f, 1f }, VectorCodec.ToFloats(vectors[0].Vector));
        Assert.Equal(new[] { 2f, 2f, 2f, 2f }, VectorCodec.ToFloats(vectors[1].Vector));
    }

    [Fact]
    public async Task Reindexing_ReplacesVectors_NeverDuplicates()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();

        Embeddings.OnImage = () => [Vec(9f, 0), Vec(8f, 1)];
        await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin"));
        var second = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Completed, second.Outcome);
        var vectors = await Db.ProductImageEmbeddings.AsNoTracking().OrderBy(e => e.ChunkIndex).ToListAsync();
        Assert.Equal(2, vectors.Count);
        Assert.Equal(new[] { 9f, 9f, 9f, 9f }, VectorCodec.ToFloats(vectors[0].Vector));
    }

    [Fact]
    public async Task TransientProviderError_SchedulesRetryWithBackoff_ThenSucceeds()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.ExceptionToThrow = new EmbeddingProviderException("provider busy", isTransient: true);

        var first = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.WillRetry, first.Outcome);
        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Pending, job.Status);
        Assert.Equal(1, job.AttemptCount);
        Assert.Equal(Clock.UtcNow.AddSeconds(30), job.NextAttemptAt);
        Assert.Equal("provider busy", job.LastError);
        Assert.Equal(0, await Db.ProductImageEmbeddings.CountAsync());

        // Not due yet.
        Assert.Equal(ProcessJobOutcome.NoJobAvailable, (await ProcessAsync()).Outcome);

        Clock.Advance(TimeSpan.FromSeconds(31));
        Embeddings.ExceptionToThrow = null;
        var retry = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Completed, retry.Outcome);
        var done = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Completed, done.Status);
        Assert.Equal(2, done.AttemptCount);
    }

    [Fact]
    public async Task TransientErrors_AreDeadLettered_WhenAttemptsAreExhausted()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.ExceptionToThrow = new EmbeddingProviderException("still down", isTransient: true);

        var outcomes = new List<ProcessJobOutcome>();
        for (var i = 0; i < Settings.MaxAttempts; i++)
        {
            outcomes.Add((await ProcessAsync()).Outcome);
            Clock.Advance(TimeSpan.FromMinutes(11)); // beyond the maximum backoff
        }

        Assert.Equal(new[] { ProcessJobOutcome.WillRetry, ProcessJobOutcome.WillRetry, ProcessJobOutcome.Failed }, outcomes);
        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Failed, job.Status);
        Assert.Equal(3, job.AttemptCount);
        Assert.Equal(ProcessJobOutcome.NoJobAvailable, (await ProcessAsync()).Outcome);
    }

    [Fact]
    public async Task PermanentProviderError_FailsImmediately()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.ExceptionToThrow = new EmbeddingProviderException("unsupported image", isTransient: false);

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Failed, result.Outcome);
        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal(IndexingJobStatus.Failed, job.Status);
        Assert.Equal(1, job.AttemptCount);
    }

    [Fact]
    public async Task UnexpectedException_IsRetried_WithoutLeakingItsMessage()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.ExceptionToThrow = new InvalidOperationException(@"secret C:\private\path");

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.WillRetry, result.Outcome);
        var job = await Db.IndexingJobs.AsNoTracking().SingleAsync();
        Assert.Equal("Unexpected error: InvalidOperationException", job.LastError);
        Assert.DoesNotContain("secret", job.LastError);
    }

    [Fact]
    public async Task MissingImageFile_FailsPermanently()
    {
        await RegisterAsync(); // file never placed in storage

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Failed, result.Outcome);
        Assert.Equal(0, Embeddings.ImageCalls);
        Assert.Contains("not found", (await Db.IndexingJobs.AsNoTracking().SingleAsync()).LastError);
    }

    [Fact]
    public async Task InactiveImage_FailsPermanently()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        var image = await Db.ProductImages.SingleAsync();
        image.Deactivate(Clock.UtcNow);
        await Db.SaveChangesAsync();

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Failed, result.Outcome);
        Assert.Equal(0, Embeddings.ImageCalls);
    }

    [Fact]
    public async Task VectorsFromAnotherModel_AreRejected_AndNothingIsStored()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.OnImage = () => [Vec(1f, 0, model: "other-model")];

        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Failed, result.Outcome);
        Assert.Contains("Unexpected model", result.Error);
        Assert.Equal(0, await Db.ProductImageEmbeddings.CountAsync());
    }

    [Fact]
    public async Task VectorsWithWrongDimensions_AreRejected()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        Embeddings.OnImage = () => [Vec(1f, 0, dims: 3)];

        Assert.Equal(ProcessJobOutcome.Failed, (await ProcessAsync()).Outcome);
        Assert.Equal(0, await Db.ProductImageEmbeddings.CountAsync());
    }

    [Fact]
    public async Task FailedReindex_KeepsExistingVectors()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();

        await Dispatcher.SendAsync(new ReindexProductCommand(1001, "admin"));
        Embeddings.OnImage = () => [Vec(1f, 0, model: "other-model")];
        var result = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Failed, result.Outcome);
        Assert.Equal(2, await Db.ProductImageEmbeddings.CountAsync()); // old vectors still searchable
    }

    [Fact]
    public async Task OldestDueJobIsProcessedFirst()
    {
        await RegisterAsync(path: "1001/a.jpg");
        Clock.Advance(TimeSpan.FromSeconds(1));
        await RegisterAsync(productId: 1002, path: "1002/b.jpg", hash: Hash('b'));
        PutFile("1001/a.jpg");
        PutFile("1002/b.jpg");

        await ProcessAsync();

        var first = await Db.ProductImageEmbeddings.AsNoTracking().Select(e => e.ProductId).Distinct().ToListAsync();
        Assert.Equal(new[] { 1001L }, first);
    }
}
