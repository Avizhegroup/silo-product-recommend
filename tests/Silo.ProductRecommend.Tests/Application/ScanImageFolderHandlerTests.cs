using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

public class ScanImageFolderHandlerTests : TestBase
{
    private static ScanEntry Entry(long productId, string path, char hash = 'a') =>
        new(path, productId, new ScannedImage(productId, path, Path.GetFileName(path), "image/jpeg", 800, 600, Hash(hash)));

    private Task<ScanImageFolderResult> ScanAsync() => Dispatcher.SendAsync(new ScanImageFolderCommand("admin"));

    [Fact]
    public async Task NewImages_AreRegistered_AndQueuedForIndexing()
    {
        Scanner.Entries.AddRange([Entry(1001, "1001/a.jpg"), Entry(1002, "1002/b.jpg", 'b')]);

        var result = await ScanAsync();

        Assert.Equal((2, 0, 0, 0, 0), (result.Created, result.Updated, result.Unchanged, result.Skipped, result.Deactivated));
        Assert.Equal(2, await Db.ProductImages.CountAsync(i => i.IsActive));
        Assert.Equal(2, await Db.IndexingJobs.CountAsync(j => j.Status == IndexingJobStatus.Pending && j.JobType == IndexingJobType.Initial));
    }

    [Fact]
    public async Task ScanThenWorkerStep_IndexesTheImage_EndToEnd()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));
        PutFile("1001/a.jpg");

        await ScanAsync();
        var processed = await ProcessAsync();

        Assert.Equal(ProcessJobOutcome.Completed, processed.Outcome);
        Assert.Equal(2, await Db.ProductImageEmbeddings.CountAsync());
    }

    [Fact]
    public async Task ScanningAgain_ChangesNothing_WhenFilesAreUnchanged()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));
        await ScanAsync();

        var second = await ScanAsync();

        Assert.Equal((0, 0, 1, 0, 0), (second.Created, second.Updated, second.Unchanged, second.Skipped, second.Deactivated));
        Assert.Equal(1, await Db.IndexingJobs.CountAsync());
    }

    [Fact]
    public async Task ChangedContent_IsUpdatedAndReindexed()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));
        PutFile("1001/a.jpg");
        await ScanAsync();
        await ProcessAsync();

        Scanner.Entries.Clear();
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg", 'b'));
        var result = await ScanAsync();

        Assert.Equal(1, result.Updated);
        Assert.Equal(Hash('b'), (await Db.ProductImages.AsNoTracking().SingleAsync()).ContentHash);
        Assert.Equal(1, await Db.IndexingJobs.CountAsync(j => j.JobType == IndexingJobType.Reindex && j.Status == IndexingJobStatus.Pending));
    }

    [Fact]
    public async Task FilesOutsideTheConvention_UnreadableFiles_AndInvalidPaths_AreSkipped()
    {
        Scanner.Entries.AddRange([
            new ScanEntry("stray.png", null, null),                                    // no product folder
            new ScanEntry("1001/broken.jpg", 1001, null),                              // unreadable / unsupported
            Entry(1001, "1001/../escape.jpg"),                                         // rejected by validation
            Entry(1001, "1001/ok.jpg")
        ]);

        var result = await ScanAsync();

        Assert.Equal((1, 3), (result.Created, result.Skipped));
        Assert.Equal(new[] { "1001/ok.jpg" }, await Db.ProductImages.Select(i => i.RelativePath).ToListAsync());
    }

    [Fact]
    public async Task ImagesWhoseFileDisappeared_AreDeactivated_AndOthersAreKept()
    {
        Scanner.Entries.AddRange([Entry(1001, "1001/a.jpg"), Entry(1002, "1002/b.jpg", 'b')]);
        await ScanAsync();

        Scanner.Entries.RemoveAll(e => e.ProductId == 1002);
        var result = await ScanAsync();

        Assert.Equal(1, result.Deactivated);
        Assert.False(result.DeactivationSkipped);
        Assert.True((await Db.ProductImages.AsNoTracking().SingleAsync(i => i.ProductId == 1001)).IsActive);
        Assert.False((await Db.ProductImages.AsNoTracking().SingleAsync(i => i.ProductId == 1002)).IsActive);
    }

    [Fact]
    public async Task AnUnreadableFile_IsNeverTreatedAsDeleted()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));
        await ScanAsync();

        Scanner.Entries.Clear();
        Scanner.Entries.Add(new ScanEntry("1001/a.jpg", 1001, null)); // locked by a copy in progress
        var result = await ScanAsync();

        Assert.Equal(0, result.Deactivated);
        Assert.True((await Db.ProductImages.AsNoTracking().SingleAsync()).IsActive);
    }

    [Fact]
    public async Task AnEmptyScan_DoesNotWipeTheIndex_BecauseTheFolderIsProbablyUnmounted()
    {
        Scanner.Entries.AddRange([Entry(1001, "1001/a.jpg"), Entry(1002, "1002/b.jpg", 'b')]);
        await ScanAsync();

        Scanner.Entries.Clear();
        var result = await ScanAsync();

        Assert.Equal(0, result.Deactivated);
        Assert.True(result.DeactivationSkipped);
        Assert.Equal(2, await Db.ProductImages.CountAsync(i => i.IsActive));
    }

    [Fact]
    public async Task AFileThatComesBack_IsReactivatedAndReindexed()
    {
        Scanner.Entries.AddRange([Entry(1001, "1001/a.jpg"), Entry(1002, "1002/b.jpg", 'b')]);
        await ScanAsync();
        Scanner.Entries.RemoveAll(e => e.ProductId == 1002);
        await ScanAsync();

        Scanner.Entries.Add(Entry(1002, "1002/b.jpg", 'b'));
        var result = await ScanAsync();

        Assert.Equal(1, result.Updated);
        Assert.True((await Db.ProductImages.AsNoTracking().SingleAsync(i => i.ProductId == 1002)).IsActive);
    }

    [Fact]
    public async Task EmptyScanOnAnEmptyDatabase_IsHarmless()
    {
        var result = await ScanAsync();

        Assert.Equal((0, 0, 0, 0, 0, false), (result.Created, result.Updated, result.Unchanged, result.Skipped, result.Deactivated, result.DeactivationSkipped));
    }

    [Fact]
    public async Task WritesAnAuditEntry()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));

        await ScanAsync();

        var audit = await Db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "ScanImageFolder");
        Assert.Equal("admin", audit.UserName);
        Assert.Contains("created=1", audit.Details);
    }

    [Fact]
    public async Task AMissingFolder_FailsTheScan_WithoutChangingAnything()
    {
        Scanner.Entries.Add(Entry(1001, "1001/a.jpg"));
        await ScanAsync();
        Scanner.Throw = new RequestValidationException("The image folder configured in ImageStorage:RootPath does not exist.");

        await Assert.ThrowsAsync<RequestValidationException>(ScanAsync);

        Assert.True((await Db.ProductImages.AsNoTracking().SingleAsync()).IsActive);
    }
}
