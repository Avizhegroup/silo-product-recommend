using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Infrastructure.ImageStorage;
using Silo.ProductRecommend.Infrastructure.Options;
using Silo.ProductRecommend.Tests.Application;

namespace Silo.ProductRecommend.Tests.Infrastructure;

public sealed class LocalImageScannerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "silo-scan-" + Guid.NewGuid().ToString("N"));

    private LocalImageScanner Scanner(long maxFileBytes = 20 * 1024 * 1024, string? root = null) =>
        new(Options.Create(new ImageStorageOptions { RootPath = root ?? _root, MaxFileBytes = maxFileBytes }));

    private string Write(string relative, byte[] bytes)
    {
        var path = Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private async Task<List<ScanEntry>> ScanAsync(LocalImageScanner? scanner = null)
    {
        var list = new List<ScanEntry>();
        await foreach (var entry in (scanner ?? Scanner()).ScanAsync(default)) list.Add(entry);
        return list;
    }

    public LocalImageScannerTests() => Directory.CreateDirectory(_root);

    [Fact]
    public async Task DescribesAValidImage_WithHashSizeTypeAndRelativePath()
    {
        var png = ImageHeaderReaderTests.Png(640, 480).Concat(new byte[5000]).ToArray();
        Write("10001/front.png", png);

        var entry = Assert.Single(await ScanAsync());

        Assert.Equal("10001/front.png", entry.RelativePath);
        Assert.Equal(10001, entry.ProductId);
        var image = entry.Image!;
        Assert.Equal((10001L, "front.png", "image/png", 640, 480), (image.ProductId, image.FileName, image.MimeType, image.Width, image.Height));
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(png)), image.ContentHash);
    }

    [Fact]
    public async Task HashCoversTheWholeFile_NotJustTheHeader()
    {
        var header = ImageHeaderReaderTests.Png(10, 10);
        var big = header.Concat(new byte[200_000]).ToArray();
        var changedTail = (byte[])big.Clone();
        changedTail[^1] = 1;
        Write("1/a.png", big);
        Write("2/a.png", changedTail);

        var entries = await ScanAsync();

        Assert.NotEqual(entries[0].Image!.ContentHash, entries[1].Image!.ContentHash);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(changedTail)), entries[1].Image!.ContentHash);
    }

    [Fact]
    public async Task SubFolders_ExtensionsAndCase_AreHandled_AndTheRestIsIgnored()
    {
        Write("10/sub/deeper/b.JPG", ImageHeaderReaderTests.Jpeg(100, 50));
        Write("10/c.webp", ImageHeaderReaderTests.WebPExtended(30, 20));
        Write("10/readme.txt", [1, 2, 3]);
        Write("10/notes.pdf", [1, 2, 3]);

        var entries = await ScanAsync();

        Assert.Equal(new[] { "10/c.webp", "10/sub/deeper/b.JPG" }, entries.Select(e => e.RelativePath)); // '/' separators, ordinal order
        Assert.Equal("image/jpeg", entries[1].Image!.MimeType);
        Assert.Equal((100, 50), (entries[1].Image!.Width, entries[1].Image!.Height));
    }

    [Theory]
    [InlineData("stray.png")]            // not inside a product folder
    [InlineData("abc/photo.png")]        // folder name is not a product id
    [InlineData("0/photo.png")]          // product ids are positive
    [InlineData("-5/photo.png")]
    [InlineData("12x/photo.png")]
    public async Task FilesOutsideTheConvention_AreReportedWithoutAProductId(string relative)
    {
        Write(relative, ImageHeaderReaderTests.Png(10, 10));

        var entry = Assert.Single(await ScanAsync());

        Assert.Equal(relative, entry.RelativePath);
        Assert.Null(entry.ProductId);
        Assert.Null(entry.Image);
    }

    [Fact]
    public async Task UnreadableOrCorruptImages_KeepTheirProductId_ButHaveNoImage()
    {
        Write("11/garbage.jpg", "this is not an image at all"u8.ToArray());
        Write("11/gif.png", "GIF89a......................."u8.ToArray());
        Write("11/truncated.png", ImageHeaderReaderTests.Png(10, 10).AsSpan(0, 15).ToArray());

        var entries = await ScanAsync();

        Assert.Equal(3, entries.Count);
        Assert.All(entries, e => Assert.Equal(11, e.ProductId));
        Assert.All(entries, e => Assert.Null(e.Image));
    }

    [Fact]
    public async Task FilesLargerThanTheLimit_AreSkipped()
    {
        Write("12/huge.png", ImageHeaderReaderTests.Png(10, 10).Concat(new byte[1000]).ToArray());

        var entry = Assert.Single(await ScanAsync(Scanner(maxFileBytes: 500)));

        Assert.Equal(12, entry.ProductId);
        Assert.Null(entry.Image);
    }

    [Fact]
    public async Task EmptyFolder_YieldsNothing() => Assert.Empty(await ScanAsync());

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task MissingConfiguration_IsAValidationError(string? root) =>
        await Assert.ThrowsAsync<RequestValidationException>(() => ScanAsync(Scanner(root: root ?? "")));

    [Fact]
    public async Task NonexistentFolder_IsAValidationError() =>
        await Assert.ThrowsAsync<RequestValidationException>(() => ScanAsync(Scanner(root: Path.Combine(_root, "nope"))));

    [Fact]
    public async Task Cancellation_StopsTheScan()
    {
        Write("1/a.png", ImageHeaderReaderTests.Png(10, 10));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in Scanner().ScanAsync(cts.Token)) { }
        });
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
