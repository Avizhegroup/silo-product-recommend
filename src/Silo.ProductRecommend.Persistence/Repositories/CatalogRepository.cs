using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Repositories;

/// <summary>
/// Reads the existing catalogue. Activity, stock and price constraints are applied in SQL; brand and currency
/// text comparisons and a final full re-check run in memory so behaviour does not depend on database collation.
/// </summary>
public sealed class CatalogRepository(ApplicationDbContext db) : ICatalogRepository
{
    private const int ChunkSize = 500;

    public async Task<IReadOnlyList<CatalogProductInfo>> GetAllowedAsync(
        IReadOnlyCollection<long> productIds, RecommendationFilters filters, CancellationToken ct)
    {
        var result = new List<CatalogProductInfo>();

        foreach (var chunk in productIds.Distinct().Chunk(ChunkSize))
        {
            var ids = chunk.ToList();
            var query = db.CatalogProducts.AsNoTracking().Where(p => ids.Contains(p.ProductId) && p.IsActive);

            if (filters.InStockOnly) query = query.Where(p => p.InStock);
            if (filters.MaxPrice is { } max) query = query.Where(p => p.Price != null && p.Price <= max);
            if (filters.MinPrice is { } min) query = query.Where(p => p.Price != null && p.Price >= min);

            foreach (var row in await query.ToListAsync(ct))
            {
                var info = ToInfo(row);
                if (filters.IsSatisfiedBy(info)) result.Add(info);
            }
        }

        return result;
    }

    private static CatalogProductInfo ToInfo(CatalogProduct p) => new(
        p.ProductId, p.Title, p.Brand, p.Category, p.Description, p.Price, p.Currency, p.InStock, ParseAttributes(p.AttributesJson));

    internal static IReadOnlyDictionary<string, string> ParseAttributes(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new Dictionary<string, string>();

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return new Dictionary<string, string>();

            return doc.RootElement.EnumerateObject()
                .Where(p => p.Value.ValueKind is JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
                .Take(50)
                .ToDictionary(p => p.Name, p => p.Value.ToString(), StringComparer.OrdinalIgnoreCase);
        }
        catch (JsonException)
        {
            return new Dictionary<string, string>(); // a bad attribute blob must never break a search
        }
    }
}
