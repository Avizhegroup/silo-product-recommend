using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Persistence;

public class CatalogRepositoryTests : TestBase
{
    private ICatalogRepository Catalog => Services.GetRequiredService<ICatalogRepository>();

    private async Task<long[]> IdsAsync(RecommendationFilters filters, params long[] candidates) =>
        (await Catalog.GetAllowedAsync(candidates, filters, default)).Select(p => p.ProductId).Order().ToArray();

    public CatalogRepositoryTests()
    {
        AddCatalogRowAsync(1, "cheap", price: 10.5m).GetAwaiter().GetResult();
        AddCatalogRowAsync(2, "mid", price: 100m, brand: "Nike").GetAwaiter().GetResult();
        AddCatalogRowAsync(3, "no price", price: null).GetAwaiter().GetResult();
        AddCatalogRowAsync(4, "sold out", price: 50m, inStock: false).GetAwaiter().GetResult();
        AddCatalogRowAsync(5, "inactive", price: 50m, active: false).GetAwaiter().GetResult();
        AddCatalogRowAsync(6, "dollars", price: 20m, currency: "USD").GetAwaiter().GetResult();
    }

    [Fact]
    public async Task InactiveProducts_AreNeverReturned() =>
        Assert.Equal(new long[] { 1, 2, 3, 4, 6 }, await IdsAsync(RecommendationFilters.None, 1, 2, 3, 4, 5, 6));

    [Fact]
    public async Task OnlyRequestedIdsAreReturned_AndUnknownIdsAreIgnored() =>
        Assert.Equal(new long[] { 2 }, await IdsAsync(RecommendationFilters.None, 2, 777));

    [Fact]
    public async Task InStockOnly_RemovesSoldOutProducts() =>
        Assert.Equal(new long[] { 1, 2, 3, 6 }, await IdsAsync(new RecommendationFilters(InStockOnly: true), 1, 2, 3, 4, 6));

    [Fact]
    public async Task MaxPrice_IsInclusive_AndExcludesUnknownPrices() =>
        Assert.Equal(new long[] { 1, 4, 6 }, await IdsAsync(new RecommendationFilters(MaxPrice: 50), 1, 2, 3, 4, 6));

    [Fact]
    public async Task MinPrice_IsInclusive_AndExcludesUnknownPrices() =>
        Assert.Equal(new long[] { 2, 4 }, await IdsAsync(new RecommendationFilters(MinPrice: 50), 1, 2, 3, 4));

    [Fact]
    public async Task PriceBand_UsesDecimalPrecision() =>
        Assert.Equal(new long[] { 1 }, await IdsAsync(new RecommendationFilters(MinPrice: 10.5m, MaxPrice: 10.5m), 1, 2));

    [Fact]
    public async Task Currency_IsMatchedCaseInsensitively() =>
        Assert.Equal(new long[] { 6 }, await IdsAsync(new RecommendationFilters(Currency: "usd"), 1, 6));

    [Fact]
    public async Task ExcludedBrands_AreMatchedCaseInsensitively_AndNullBrandsSurvive() =>
        Assert.Equal(new long[] { 1, 3 }, await IdsAsync(new RecommendationFilters(ExcludedBrands: ["NIKE"]), 1, 2, 3));

    [Fact]
    public async Task ManyIds_AreProcessedInChunks()
    {
        for (var id = 1000; id < 1600; id++) await AddCatalogRowAsync(id, $"bulk {id}", price: 5m);
        var ids = Enumerable.Range(1000, 600).Select(i => (long)i).ToArray();

        Assert.Equal(600, (await Catalog.GetAllowedAsync(ids, RecommendationFilters.None, default)).Count);
    }

    [Fact]
    public async Task Attributes_AreParsedLeniently()
    {
        await AddCatalogRowAsync(10, "attrs", attributesJson: """{"color":"black","size":42,"waterproof":true,"nested":{"a":1}}""");
        await AddCatalogRowAsync(11, "broken", attributesJson: "{ not json");
        await AddCatalogRowAsync(12, "array", attributesJson: "[1,2]");

        var found = (await Catalog.GetAllowedAsync([10L, 11L, 12L], RecommendationFilters.None, default)).ToDictionary(p => p.ProductId);

        Assert.Equal("black", found[10].Attributes["color"]);
        Assert.Equal("42", found[10].Attributes["size"]);
        Assert.Equal("True", found[10].Attributes["waterproof"]);
        Assert.False(found[10].Attributes.ContainsKey("nested"));
        Assert.Empty(found[11].Attributes);   // a bad attribute blob must never break a search
        Assert.Empty(found[12].Attributes);
    }
}

public class VectorSearchRepositoryTests : TestBase
{
    private IVectorSearchRepository Search => Services.GetRequiredService<IVectorSearchRepository>();

    private Task<IReadOnlyList<VectorHit>> SearchAsync(float[]? query = null, int top = 10, string model = "test-model", string version = "v1") =>
        Search.SearchAsync(query ?? [1, 0, 0, 0], model, version, top, default);

    [Fact]
    public async Task ReturnsHitsBestFirst_WithImageAndProductIds()
    {
        var a = await SeedProductAsync(1, [1, 0, 0, 0]);
        await SeedProductAsync(2, [.6f, .8f, 0, 0]);
        await SeedProductAsync(3, [0, 1, 0, 0]);

        var hits = await SearchAsync();

        Assert.Equal(new long[] { 1, 2, 3 }, hits.Select(h => h.ProductId));
        Assert.Equal(a.Id, hits[0].ProductImageId);
        Assert.Equal(1f, hits[0].Score, 4);
        Assert.Equal(0.6f, hits[1].Score, 4);
        Assert.Equal(0f, hits[2].Score, 4);
    }

    [Fact]
    public async Task OnlyTheBestTopHitsAreKept()
    {
        for (var i = 1; i <= 10; i++) await SeedProductAsync(i, [1f, i * 0.1f, 0, 0]); // similarity falls as i grows

        var hits = await SearchAsync(top: 3);

        Assert.Equal(new long[] { 1, 2, 3 }, hits.Select(h => h.ProductId));
    }

    [Fact]
    public async Task InactiveImages_OtherModels_OtherVersions_AndOtherDimensions_AreNeverSearched()
    {
        await SeedProductAsync(1, [1, 0, 0, 0]);
        await SeedProductAsync(2, [1, 0, 0, 0], imageActive: false);
        await SeedProductAsync(3, [1, 0, 0, 0], modelVersion: "v0");

        Assert.Equal(new long[] { 1 }, (await SearchAsync()).Select(h => h.ProductId));
        Assert.Empty(await SearchAsync(model: "other-model"));
        Assert.Empty(await SearchAsync(version: "v9"));
        Assert.Empty(await SearchAsync(query: [1, 0, 0])); // 3-dimensional query vs 4-dimensional store
    }

    [Fact]
    public async Task CorruptStoredVectors_AreSkipped_NotRanked()
    {
        var good = await SeedProductAsync(1, [0, 1, 0, 0]);
        var bad = await SeedProductAsync(2, [1, 0, 0, 0]);
        var row = await Db.ProductImageEmbeddings.SingleAsync(e => e.ProductImageId == bad.Id);
        row.Vector = new byte[5]; // Dimensions still says 4
        await Db.SaveChangesAsync();

        var hits = await SearchAsync();

        Assert.Equal(new[] { good.Id }, hits.Select(h => h.ProductImageId));
    }

    [Fact]
    public async Task EmptyIndexOrNonPositiveTop_ReturnsNothing()
    {
        Assert.Empty(await SearchAsync());
        await SeedProductAsync(1, [1, 0, 0, 0]);
        Assert.Empty(await SearchAsync(top: 0));
    }

    [Fact]
    public async Task EqualScores_AreOrderedDeterministically()
    {
        var first = await SeedProductAsync(1, [1, 0, 0, 0]);
        var second = await SeedProductAsync(2, [1, 0, 0, 0]);

        Assert.Equal(new[] { first.Id, second.Id }, (await SearchAsync()).Select(h => h.ProductImageId));
    }

    [Fact]
    public async Task ProductsWithSeveralChunks_ReturnEachChunkAsAHit()
    {
        var image = await SeedProductAsync(1, [1, 0, 0, 0]);
        Db.ProductImageEmbeddings.Add(new ProductImageEmbedding
        {
            ProductImageId = image.Id, ProductId = 1, ModelId = "test-model", ModelVersion = "v1", Dimensions = 4, ChunkIndex = 1,
            Vector = VectorCodec.ToBytes([0, 1, 0, 0]), Normalization = "L2", SourceContentHash = image.ContentHash, CreatedAt = Clock.UtcNow
        });
        await Db.SaveChangesAsync();

        var hits = await SearchAsync();

        Assert.Equal(new[] { 0, 1 }, hits.Select(h => h.ChunkIndex));
    }
}
