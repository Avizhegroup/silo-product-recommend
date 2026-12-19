using System.Globalization;
using Microsoft.AspNetCore.Http;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Recommendations;

namespace Silo.ProductRecommend.Web.Endpoints;

/// <summary>JSON body of a text-only search (issue #1, section 11.1).</summary>
public sealed record SearchJsonRequest(string? Query, SearchJsonFilters? Filters, int? Page, int? PageSize);

public sealed record SearchJsonFilters(
    decimal? MinPrice, decimal? MaxPrice, string? Currency, bool? InStockOnly, List<string>? ExcludedBrands);

/// <summary>
/// Turns an HTTP request into a command. Accepts <c>application/json</c> (text) or <c>multipart/form-data</c>
/// (text and/or image). Only syntax is handled here; business rules (sniffing the real image type, size, ranges) are
/// validated by the Application layer so they also apply to every other caller.
/// </summary>
public static class RecommendationRequestBinder
{
    public static async Task<RecommendProductsCommand> BindAsync(
        HttpRequest request, string requestedBy, RecommendationSettings settings, CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            return await BindFormAsync(await request.ReadFormAsync(ct), requestedBy, settings, ct);
        }

        SearchJsonRequest? body;
        try
        {
            body = await request.ReadFromJsonAsync<SearchJsonRequest>(ct);
        }
        catch (System.Text.Json.JsonException)
        {
            throw new RequestValidationException("Request body is not valid JSON.");
        }

        if (body is null) throw new RequestValidationException("Request body is required.");

        var f = body.Filters;
        return new RecommendProductsCommand(
            body.Query, null,
            new RecommendationFilters(f?.MinPrice, f?.MaxPrice, f?.Currency, f?.InStockOnly ?? false, f?.ExcludedBrands),
            body.Page ?? 1, body.PageSize ?? settings.DefaultPageSize, requestedBy);
    }

    public static async Task<RecommendProductsCommand> BindFormAsync(
        IFormCollection form, string requestedBy, RecommendationSettings settings, CancellationToken ct)
    {
        byte[]? image = null;
        if (form.Files.GetFile("image") is { Length: > 0 } file)
        {
            if (file.Length > settings.MaxQueryImageBytes)
                throw new RequestValidationException("Image is too large.");

            await using var stream = file.OpenReadStream();
            using var buffer = new MemoryStream((int)file.Length);
            await stream.CopyToAsync(buffer, ct);
            image = buffer.ToArray();
        }

        var brands = form["excludedBrands"]
            .SelectMany(v => (v ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .ToList();

        return new RecommendProductsCommand(
            form["query"].FirstOrDefault(),
            image,
            new RecommendationFilters(
                ParseDecimal(form, "minPrice"), ParseDecimal(form, "maxPrice"),
                form["currency"].FirstOrDefault(), ParseBool(form, "inStockOnly"), brands),
            ParseInt(form, "page") ?? 1,
            ParseInt(form, "pageSize") ?? settings.DefaultPageSize,
            requestedBy);
    }

    private static decimal? ParseDecimal(IFormCollection form, string name)
    {
        var raw = form[name].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out var v)
            ? v : throw new RequestValidationException($"'{name}' is not a valid number.");
    }

    private static int? ParseInt(IFormCollection form, string name)
    {
        var raw = form[name].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) return null;
        return int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var v)
            ? v : throw new RequestValidationException($"'{name}' is not a valid integer.");
    }

    private static bool ParseBool(IFormCollection form, string name)
    {
        var raw = form[name].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(raw)) return false;
        return bool.TryParse(raw, out var v) ? v : throw new RequestValidationException($"'{name}' must be true or false.");
    }
}
