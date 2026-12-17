using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.ImageStorage;

/// <summary>Reads images from a local/NAS folder. The only code allowed to turn a relative path into a file path.</summary>
public sealed class LocalImageStorage : IImageStorage
{
    private readonly string _root;

    public LocalImageStorage(IOptions<ImageStorageOptions> options)
    {
        var rootPath = options.Value.RootPath;
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            throw new InvalidOperationException("ImageStorage:RootPath is not configured.");
        }

        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(rootPath));
    }

    public Task<Stream> OpenReadAsync(string relativePath, CancellationToken ct)
    {
        var fullPath = Resolve(relativePath);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Image file not found.");
        }

        Stream stream = new FileStream(fullPath, FileMode.Open, FileAccess.Read, FileShare.Read,
            bufferSize: 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Task.FromResult(stream);
    }

    /// <summary>Rejects rooted paths and any path that escapes the storage root (path traversal).</summary>
    internal string Resolve(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath) || relativePath.Contains('\0'))
        {
            throw new ArgumentException("Invalid image path.", nameof(relativePath));
        }

        var fullPath = Path.GetFullPath(Path.Combine(_root, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!fullPath.StartsWith(_root + Path.DirectorySeparatorChar, comparison))
        {
            throw new ArgumentException("Image path escapes the storage root.", nameof(relativePath));
        }

        return fullPath;
    }
}
