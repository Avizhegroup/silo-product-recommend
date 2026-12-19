using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;

namespace Silo.ProductRecommend.Application.Services;

public sealed record PipelineInput(
    string? QueryText,
    byte[]? QueryImage,
    string? QueryImageMime,
    RecommendationFilters Filters,
    int Page,
    int PageSize,
    bool UseLlm = true);

/// <summary>Validates and normalises customer input before any paid external call is made.</summary>
public static class RecommendationInputValidator
{
    public static PipelineInput Validate(PipelineInput input, RecommendationSettings settings)
    {
        var text = string.IsNullOrWhiteSpace(input.QueryText) ? null : input.QueryText.Trim();
        var image = input.QueryImage is { Length: > 0 } ? input.QueryImage : null;

        if (text is null && image is null)
            throw new RequestValidationException("Provide a text query, an image, or both.");
        if (text is { } t && t.Length > settings.MaxQueryLength)
            throw new RequestValidationException($"Query text is longer than {settings.MaxQueryLength} characters.");

        string? mime = null;
        if (image is not null)
        {
            if (image.Length > settings.MaxQueryImageBytes)
                throw new RequestValidationException("Image is too large.");
            mime = ImageSniffer.Detect(image)
                ?? throw new RequestValidationException("Unsupported image content. Use JPEG, PNG or WebP.");
        }

        if (input.Page < 1)
            throw new RequestValidationException("Page must be at least 1.");
        if (input.PageSize < 1 || input.PageSize > settings.MaxPageSize)
            throw new RequestValidationException($"PageSize must be between 1 and {settings.MaxPageSize}.");

        var f = input.Filters ?? RecommendationFilters.None;
        if (f.MinPrice is < 0 || f.MaxPrice is < 0)
            throw new RequestValidationException("Prices cannot be negative.");
        if (f.MinPrice is { } min && f.MaxPrice is { } max && min > max)
            throw new RequestValidationException("MinPrice cannot exceed MaxPrice.");
        if (f.Currency is { Length: > 10 })
            throw new RequestValidationException("Currency is too long.");

        var brands = f.Excluded.Where(b => !string.IsNullOrWhiteSpace(b)).Select(b => b.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (brands.Count > 50 || brands.Any(b => b.Length > 100))
            throw new RequestValidationException("Too many or too long excluded brands.");

        return input with
        {
            QueryText = text,
            QueryImage = image,
            QueryImageMime = mime,
            Filters = f with { Currency = string.IsNullOrWhiteSpace(f.Currency) ? null : f.Currency.Trim(), ExcludedBrands = brands }
        };
    }
}
