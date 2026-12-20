using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Application.Features.Indexing.Commands;

/// <summary>
/// Synchronises the image folder with the database: registers new and changed images (which queues them for
/// indexing), leaves unchanged ones alone, and deactivates images whose file has disappeared.
/// </summary>
public sealed record ScanImageFolderCommand(string RequestedBy) : ICommand<ScanImageFolderResult>;

public sealed class ScanImageFolderHandler(
    IProductImageScanner scanner,
    ICommandHandler<RegisterProductImageCommand, RegisterImageResult> register,
    IProductImageRepository images,
    IAuditService audit,
    TimeProvider clock) : ICommandHandler<ScanImageFolderCommand, ScanImageFolderResult>
{
    public async Task<ScanImageFolderResult> HandleAsync(ScanImageFolderCommand cmd, CancellationToken ct)
    {
        int created = 0, updated = 0, unchanged = 0, skipped = 0;
        var seen = new HashSet<(long ProductId, string Path)>();

        await foreach (var entry in scanner.ScanAsync(ct))
        {
            if (entry.ProductId is not { } productId)
            {
                skipped++; // file outside the "{productId}/..." convention
                continue;
            }

            // Every file that EXISTS counts as seen, even if it cannot be read right now (locked, half-copied):
            // a temporary read problem must never deactivate an already indexed image.
            seen.Add((productId, entry.RelativePath));

            if (entry.Image is not { } image)
            {
                skipped++;
                continue;
            }

            try
            {
                var result = await register.HandleAsync(new RegisterProductImageCommand(
                    image.ProductId, image.RelativePath, image.FileName, image.MimeType, image.Width, image.Height, image.ContentHash), ct);

                switch (result.Outcome)
                {
                    case RegisterImageOutcome.Created: created++; break;
                    case RegisterImageOutcome.Updated: updated++; break;
                    default: unchanged++; break;
                }
            }
            catch (RequestValidationException)
            {
                skipped++; // e.g. path too long, dimensions out of range
            }
        }

        var (deactivated, deactivationSkipped) = await DeactivateMissingAsync(seen, ct);

        var summary = new ScanImageFolderResult(created, updated, unchanged, skipped, deactivated, deactivationSkipped);
        await audit.WriteAsync(cmd.RequestedBy, "ScanImageFolder", "ProductImage", null,
            $"created={created}; updated={updated}; unchanged={unchanged}; skipped={skipped}; deactivated={deactivated}", ct);
        return summary;
    }

    private async Task<(int Deactivated, bool Skipped)> DeactivateMissingAsync(HashSet<(long ProductId, string Path)> seen, CancellationToken ct)
    {
        var active = await images.GetActiveKeysAsync(ct);
        var missing = active.Where(k => !seen.Contains((k.ProductId, k.RelativePath))).ToList();
        if (missing.Count == 0) return (0, false);

        // Safety net: an empty scan against a populated database almost always means the folder is unmounted or the
        // path is wrong, not that every image was deleted. Do not wipe the index in that case.
        if (seen.Count == 0) return (0, true);

        var now = clock.GetUtcNow().UtcDateTime;
        var count = 0;
        foreach (var key in missing)
        {
            var image = await images.GetByIdAsync(key.Id, ct);
            if (image is null || !image.IsActive) continue;

            image.Deactivate(now);
            await images.UpdateAsync(image, ct);
            count++;
        }

        return (count, false);
    }
}
