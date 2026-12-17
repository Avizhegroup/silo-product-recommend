using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Application.Features.Indexing.Commands;

public enum RegisterImageOutcome { Created, Updated, Unchanged }

public sealed record RegisterImageResult(RegisterImageOutcome Outcome, long ImageId, long? JobId);

/// <summary>Called by catalogue synchronisation when an image is added, replaced or re-scanned.</summary>
public sealed record RegisterProductImageCommand(
    long ProductId,
    string RelativePath,
    string FileName,
    string MimeType,
    int Width,
    int Height,
    string ContentHash) : ICommand<RegisterImageResult>;

public sealed class RegisterProductImageHandler(
    IProductImageRepository images,
    IndexingJobScheduler scheduler,
    ITransactionRunner tx,
    TimeProvider clock) : ICommandHandler<RegisterProductImageCommand, RegisterImageResult>
{
    public async Task<RegisterImageResult> HandleAsync(RegisterProductImageCommand cmd, CancellationToken ct)
    {
        Validate(cmd);
        var hash = cmd.ContentHash.ToLowerInvariant();
        var now = clock.GetUtcNow().UtcDateTime;

        return await tx.ExecuteAsync(async () =>
        {
            var image = await images.GetByProductAndPathAsync(cmd.ProductId, cmd.RelativePath, ct);

            if (image is null)
            {
                image = new ProductImage
                {
                    ProductId = cmd.ProductId,
                    RelativePath = cmd.RelativePath,
                    CreatedAt = now
                };
                image.UpdateContent(cmd.FileName, hash, cmd.MimeType.ToLowerInvariant(), cmd.Width, cmd.Height, now);
                await images.AddAsync(image, ct);

                var created = await scheduler.EnqueueAsync(image.Id, IndexingJobType.Initial, ct);
                return new RegisterImageResult(RegisterImageOutcome.Created, image.Id, created?.Id);
            }

            // Unchanged images are never re-indexed (issue #1, section 6.1).
            if (image.IsActive && image.HasSameContentAs(hash))
            {
                return new RegisterImageResult(RegisterImageOutcome.Unchanged, image.Id, null);
            }

            image.UpdateContent(cmd.FileName, hash, cmd.MimeType.ToLowerInvariant(), cmd.Width, cmd.Height, now);
            await images.UpdateAsync(image, ct);

            var job = await scheduler.EnqueueAsync(image.Id, IndexingJobType.Reindex, ct);
            return new RegisterImageResult(RegisterImageOutcome.Updated, image.Id, job?.Id);
        });
    }

    private static void Validate(RegisterProductImageCommand cmd)
    {
        if (cmd.ProductId <= 0)
            throw new RequestValidationException("ProductId must be positive.");
        ImageRules.ValidateRelativePath(cmd.RelativePath);
        if (string.IsNullOrWhiteSpace(cmd.FileName) || cmd.FileName.Length > 260)
            throw new RequestValidationException("File name is required (max 260 characters).");
        if (!ImageRules.AllowedMimeTypes.Contains(cmd.MimeType ?? string.Empty))
            throw new RequestValidationException("Unsupported image type.");
        if (cmd.Width is <= 0 or > ImageRules.MaxDimension || cmd.Height is <= 0 or > ImageRules.MaxDimension)
            throw new RequestValidationException("Image dimensions are outside the allowed range.");
        if (!ImageRules.IsValidSha256(cmd.ContentHash))
            throw new RequestValidationException("ContentHash must be a SHA-256 hex string.");
    }
}
