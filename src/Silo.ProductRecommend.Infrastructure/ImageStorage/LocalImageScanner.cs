using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.ImageStorage;

/// <summary>
/// Scans the image folder. Convention: <c>{productId}/{any name}.jpg|jpeg|png|webp</c> (sub-folders below the product
/// folder are allowed). Each file is read once, streaming: the SHA-256 is computed over the whole file while the first
/// 64 KB are kept to determine the real type and pixel size.
/// </summary>
public sealed class LocalImageScanner(IOptions<ImageStorageOptions> options) : IProductImageScanner
{
    private const int HeaderBytes = 64 * 1024;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp" };

    public async IAsyncEnumerable<ScanEntry> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        var configured = options.Value.RootPath;
        if (string.IsNullOrWhiteSpace(configured) || !Directory.Exists(configured))
        {
            throw new RequestValidationException("The image folder configured in ImageStorage:RootPath does not exist.");
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(configured));

        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            if (!Extensions.Contains(Path.GetExtension(file))) continue;

            var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            var slash = relative.IndexOf('/');
            if (slash <= 0 || !long.TryParse(relative.AsSpan(0, slash), NumberStyles.None, CultureInfo.InvariantCulture, out var productId) || productId <= 0)
            {
                yield return new ScanEntry(relative, null, null);
                continue;
            }

            ScannedImage? image = null;
            try
            {
                image = await DescribeAsync(file, relative, productId, ct);
            }
            catch (IOException) { /* locked or half-copied: reported as unreadable, retried at the next scan */ }
            catch (UnauthorizedAccessException) { }

            yield return new ScanEntry(relative, productId, image);
        }
    }

    private async Task<ScannedImage?> DescribeAsync(string file, string relative, long productId, CancellationToken ct)
    {
        if (new FileInfo(file).Length > options.Value.MaxFileBytes) return null;

        await using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

        var header = new byte[HeaderBytes];
        var headerLength = 0;
        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            if (headerLength < HeaderBytes)
            {
                var take = Math.Min(read, HeaderBytes - headerLength);
                Array.Copy(buffer, 0, header, headerLength, take);
                headerLength += take;
            }
        }

        var head = header.AsSpan(0, headerLength);
        var mime = ImageSniffer.Detect(head);
        var size = ImageHeaderReader.TryReadSize(head);
        if (mime is null || size is null) return null;

        return new ScannedImage(productId, relative, Path.GetFileName(file), mime, size.Value.Width, size.Value.Height,
            Convert.ToHexStringLower(hash.GetHashAndReset()));
    }
}
