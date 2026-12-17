using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Infrastructure.ImageStorage;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Tests.Infrastructure;

public sealed class LocalImageStorageTests : IDisposable
{
    private readonly string _parent = Path.Combine(Path.GetTempPath(), "silo-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _root;
    private readonly LocalImageStorage _storage;

    public LocalImageStorageTests()
    {
        _root = Path.Combine(_parent, "root");
        Directory.CreateDirectory(Path.Combine(_root, "10001"));
        File.WriteAllBytes(Path.Combine(_root, "10001", "a.jpg"), [1, 2, 3, 4]);

        // Files OUTSIDE the root that traversal attempts would love to reach.
        File.WriteAllText(Path.Combine(_parent, "secret.txt"), "secret");
        Directory.CreateDirectory(Path.Combine(_parent, "root-evil"));
        File.WriteAllText(Path.Combine(_parent, "root-evil", "x.txt"), "evil");

        _storage = new LocalImageStorage(Options.Create(new ImageStorageOptions { RootPath = _root }));
    }

    [Fact]
    public async Task ReadsFileUnderRoot()
    {
        await using var stream = await _storage.OpenReadAsync("10001/a.jpg", default);
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, buffer.ToArray());
    }

    [Fact]
    public async Task MissingFile_ThrowsFileNotFound() =>
        await Assert.ThrowsAsync<FileNotFoundException>(() => _storage.OpenReadAsync("10001/nope.jpg", default));

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("10001/../../secret.txt")]
    [InlineData("../root-evil/x.txt")] // sibling folder sharing the root's name prefix
    [InlineData("")]
    [InlineData("  ")]
    public async Task PathsOutsideRoot_AreRejected(string path) =>
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.OpenReadAsync(path, default));

    [Fact]
    public async Task AbsolutePaths_AreRejected()
    {
        var absolute = Path.Combine(_parent, "secret.txt");
        await Assert.ThrowsAsync<ArgumentException>(() => _storage.OpenReadAsync(absolute, default));
    }

    [Fact]
    public void MissingRootConfiguration_FailsFast() =>
        Assert.Throws<InvalidOperationException>(() =>
            new LocalImageStorage(Options.Create(new ImageStorageOptions { RootPath = " " })));

    public void Dispose()
    {
        if (Directory.Exists(_parent)) Directory.Delete(_parent, recursive: true);
    }
}
