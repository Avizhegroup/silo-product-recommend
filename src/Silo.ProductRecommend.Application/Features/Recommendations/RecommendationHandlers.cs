using System.Text.Json;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Application.Features.Recommendations;

/// <summary>Runs the recommendation workflow and stores the result so it can be fetched again by id.</summary>
public sealed record RecommendProductsCommand(
    string? QueryText,
    byte[]? Image,
    RecommendationFilters Filters,
    int Page,
    int PageSize,
    string RequestedBy) : ICommand<RecommendationResultDto>;

public sealed class RecommendProductsHandler(
    RecommendationPipeline pipeline,
    IRecommendationRepository history,
    IndexingSettings indexing,
    TimeProvider clock) : ICommandHandler<RecommendProductsCommand, RecommendationResultDto>
{
    public async Task<RecommendationResultDto> HandleAsync(RecommendProductsCommand cmd, CancellationToken ct)
    {
        PipelineResult result;
        try
        {
            result = await pipeline.ExecuteAsync(
                new PipelineInput(cmd.QueryText, cmd.Image, null, cmd.Filters ?? RecommendationFilters.None, cmd.Page, cmd.PageSize), ct);
        }
        catch (RequestValidationException)
        {
            RecommendationMetrics.RecordFailure("validation");
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            RecommendationMetrics.RecordFailure(ex.GetType().Name);
            throw;
        }

        var publicId = Guid.NewGuid();
        var dto = new RecommendationResultDto(
            QueryId: RecommendationIds.Format(publicId),
            Mode: result.Mode.ToString(),
            Requirements: result.Requirements,
            Products: result.Products,
            Page: cmd.Page,
            PageSize: cmd.PageSize,
            TotalCount: result.TotalCandidates,
            Warnings: result.Warnings,
            UsedRerank: result.UsedRerank,
            ModelId: indexing.ModelId,
            ModelVersion: indexing.ModelVersion,
            Timings: result.Timings);

        await history.AddAsync(new RecommendationRequest
        {
            PublicId = publicId,
            RequestedBy = cmd.RequestedBy,
            QueryText = cmd.QueryText?.Trim() is { Length: > 0 } q ? Truncate(q, RecommendationRequest.MaxQueryLength) : null,
            HasImage = cmd.Image is { Length: > 0 },
            Mode = result.Mode,
            RequirementsJson = result.Requirements is null ? null : JsonSerializer.Serialize(result.Requirements, RecommendationJson.Options),
            ResultJson = JsonSerializer.Serialize(dto, RecommendationJson.Options),
            ResultCount = result.Products.Count,
            UsedRerank = result.UsedRerank,
            Degraded = result.Warnings.Count > 0,
            EmbeddingMs = result.Timings.EmbeddingMs,
            RetrievalMs = result.Timings.RetrievalMs,
            LlmMs = result.Timings.LlmMs,
            TotalMs = result.Timings.TotalMs,
            CreatedAt = clock.GetUtcNow().UtcDateTime
        }, ct);

        RecommendationMetrics.RecordRequest(result.Mode.ToString(), result.Timings.TotalMs, result.Warnings.Count > 0, result.UsedRerank);
        return dto;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}

public static class RecommendationIds
{
    private const string Prefix = "rec-";

    public static string Format(Guid id) => Prefix + id.ToString("N");

    public static bool TryParse(string? value, out Guid id)
    {
        id = Guid.Empty;
        return value is not null && value.StartsWith(Prefix, StringComparison.Ordinal)
            && Guid.TryParseExact(value[Prefix.Length..], "N", out id);
    }
}

/// <summary>Returns a stored result. Only its owner or an administrator may read it; others get <c>null</c> (404).</summary>
public sealed record GetRecommendationQuery(string QueryId, string RequestedBy, bool IsAdministrator) : IQuery<RecommendationResultDto?>;

public sealed class GetRecommendationHandler(IRecommendationRepository history)
    : IQueryHandler<GetRecommendationQuery, RecommendationResultDto?>
{
    public async Task<RecommendationResultDto?> HandleAsync(GetRecommendationQuery query, CancellationToken ct)
    {
        if (!RecommendationIds.TryParse(query.QueryId, out var id)) return null;

        var stored = await history.GetByPublicIdAsync(id, ct);
        if (stored is null) return null;
        if (!query.IsAdministrator && !string.Equals(stored.RequestedBy, query.RequestedBy, StringComparison.Ordinal)) return null;

        return JsonSerializer.Deserialize<RecommendationResultDto>(stored.ResultJson, RecommendationJson.Options);
    }
}

/// <summary>Secure image retrieval: files are only served through the app, never from a public folder.</summary>
public sealed record GetProductImageQuery(long ProductId, Guid ImageId) : IQuery<ProductImageFile?>;

public sealed class GetProductImageHandler(IProductImageRepository images, IImageStorage storage)
    : IQueryHandler<GetProductImageQuery, ProductImageFile?>
{
    public async Task<ProductImageFile?> HandleAsync(GetProductImageQuery query, CancellationToken ct)
    {
        var image = await images.GetByPublicIdAsync(query.ImageId, ct);
        if (image is null || !image.IsActive || image.ProductId != query.ProductId) return null;

        try
        {
            return new ProductImageFile(await storage.OpenReadAsync(image.RelativePath, ct), image.MimeType);
        }
        catch (FileNotFoundException)
        {
            return null;
        }
    }
}
