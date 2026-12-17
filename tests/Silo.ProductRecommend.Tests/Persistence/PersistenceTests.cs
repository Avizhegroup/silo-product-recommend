using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Persistence;

public class PersistenceTests : TestBase
{
    private static ProductImage NewImage(long productId = 1, string path = "1/a.jpg") => new()
    {
        ProductId = productId, RelativePath = path, FileName = "a.jpg", ContentHash = new string('a', 64),
        MimeType = "image/jpeg", Width = 1, Height = 1, IsActive = true,
        CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
    };

    private static ProductImageEmbedding NewEmbedding(long imageId, int chunk) => new()
    {
        ProductImageId = imageId, ProductId = 1, ModelId = "m", ModelVersion = "1", Dimensions = 2, ChunkIndex = chunk,
        Vector = VectorCodec.ToBytes([0.5f, 1.5f]), Normalization = "L2", SourceContentHash = new string('a', 64),
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task SameProductAndPath_CannotBeStoredTwice()
    {
        Db.ProductImages.Add(NewImage());
        await Db.SaveChangesAsync();

        Db.ProductImages.Add(NewImage());
        await Assert.ThrowsAsync<DbUpdateException>(() => Db.SaveChangesAsync());
    }

    [Fact]
    public async Task DuplicateChunkForSameImageAndModel_IsRejected()
    {
        var image = NewImage();
        Db.ProductImages.Add(image);
        await Db.SaveChangesAsync();

        var repo = Services.GetRequiredService<IProductImageEmbeddingRepository>();
        await Assert.ThrowsAsync<DbUpdateException>(() =>
            repo.ReplaceForImageAsync(image.Id, [NewEmbedding(image.Id, 0), NewEmbedding(image.Id, 0)], default));
    }

    [Fact]
    public async Task ReplaceForImage_RemovesOldVectorsAndStoresNewOnes()
    {
        var image = NewImage();
        Db.ProductImages.Add(image);
        await Db.SaveChangesAsync();
        var repo = Services.GetRequiredService<IProductImageEmbeddingRepository>();

        await repo.ReplaceForImageAsync(image.Id, [NewEmbedding(image.Id, 0), NewEmbedding(image.Id, 1)], default);
        await repo.ReplaceForImageAsync(image.Id, [NewEmbedding(image.Id, 0)], default);

        var stored = await Db.ProductImageEmbeddings.AsNoTracking().SingleAsync();
        Assert.Equal(new[] { 0.5f, 1.5f }, VectorCodec.ToFloats(stored.Vector));
    }

    [Fact]
    public async Task DeletingAnImage_CascadesToJobsAndVectors()
    {
        await RegisterAsync();
        PutFile("1001/a.jpg");
        await ProcessAsync();
        Assert.True(await Db.IndexingJobs.AnyAsync());
        Assert.True(await Db.ProductImageEmbeddings.AnyAsync());

        Db.ProductImages.Remove(await Db.ProductImages.SingleAsync());
        await Db.SaveChangesAsync();

        Assert.False(await Db.IndexingJobs.AnyAsync());
        Assert.False(await Db.ProductImageEmbeddings.AnyAsync());
    }

    [Fact]
    public async Task Claim_MovesJobToProcessing_WithLease_AndOnlyOneWorkerWins()
    {
        await RegisterAsync();
        var jobs = Services.GetRequiredService<IIndexingJobRepository>();

        var first = await jobs.TryClaimNextAsync(Clock.UtcNow, TimeSpan.FromMinutes(5), default);
        var second = await jobs.TryClaimNextAsync(Clock.UtcNow, TimeSpan.FromMinutes(5), default);

        Assert.NotNull(first);
        Assert.Equal(IndexingJobStatus.Processing, first.Status);
        Assert.Equal(1, first.AttemptCount);
        Assert.Equal(Clock.UtcNow.AddMinutes(5), first.LeaseExpiresAt);
        Assert.Null(second);
    }

    [Fact]
    public async Task Claim_IgnoresJobsScheduledInTheFuture()
    {
        await RegisterAsync();
        var job = await Db.IndexingJobs.SingleAsync();
        job.NextAttemptAt = Clock.UtcNow.AddMinutes(1);
        await Db.SaveChangesAsync();

        var jobs = Services.GetRequiredService<IIndexingJobRepository>();
        Assert.Null(await jobs.TryClaimNextAsync(Clock.UtcNow, TimeSpan.FromMinutes(5), default));
        Assert.NotNull(await jobs.TryClaimNextAsync(Clock.UtcNow.AddMinutes(2), TimeSpan.FromMinutes(5), default));
    }

    [Fact]
    public async Task TransactionRunner_RollsBackAndClearsTracker_OnFailure()
    {
        var tx = Services.GetRequiredService<ITransactionRunner>();

        await Assert.ThrowsAsync<InvalidOperationException>(() => tx.ExecuteAsync<int>(async () =>
        {
            Db.AuditLogs.Add(new AuditLog { UserName = "u", Action = "a", EntityType = "e", CreatedAt = DateTime.UtcNow });
            await Db.SaveChangesAsync();
            throw new InvalidOperationException("boom");
        }));

        Assert.Equal(0, await Db.AuditLogs.CountAsync());
        Assert.Empty(Db.ChangeTracker.Entries());
    }

    [Fact]
    public async Task TransactionRunner_IsReentrant_AndCommitsOnce()
    {
        var tx = Services.GetRequiredService<ITransactionRunner>();

        var result = await tx.ExecuteAsync(async () =>
        {
            var inner = await tx.ExecuteAsync(() => Task.FromResult(Db.Database.CurrentTransaction is not null));
            Db.AuditLogs.Add(new AuditLog { UserName = "u", Action = "a", EntityType = "e", CreatedAt = DateTime.UtcNow });
            await Db.SaveChangesAsync();
            return inner;
        });

        Assert.True(result);
        Assert.Null(Db.Database.CurrentTransaction);
        Assert.Equal(1, await Db.AuditLogs.CountAsync());
    }

    [Fact]
    public async Task AuditService_TruncatesOverlongValues()
    {
        var audit = Services.GetRequiredService<IAuditService>();
        await audit.WriteAsync(new string('u', 400), "Action", "Type", null, new string('d', 5000), default);

        var row = await Db.AuditLogs.AsNoTracking().SingleAsync();
        Assert.Equal(256, row.UserName.Length);
        Assert.Equal(2000, row.Details!.Length);
        Assert.Equal(Clock.UtcNow, row.CreatedAt);
    }

    [Fact]
    public async Task AuditService_UsesPlaceholder_ForBlankUser()
    {
        await Services.GetRequiredService<IAuditService>().WriteAsync(" ", "A", "T", null, null, default);
        Assert.Equal("unknown", (await Db.AuditLogs.AsNoTracking().SingleAsync()).UserName);
    }
}
