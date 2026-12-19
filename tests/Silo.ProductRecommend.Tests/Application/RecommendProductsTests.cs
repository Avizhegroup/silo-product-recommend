using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Recommendations;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Application.Services;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Application;

/// <summary>
/// End-to-end workflow tests: real EF/SQLite for vectors, catalogue and history; fakes for the embedding model and
/// the two LLM steps. Query vector (text) is [1,0,0,0]; similarities: 101=1.0, 104=0.99, 102=0.8, 103=0, 105 inactive.
/// </summary>
public class RecommendProductsTests : TestBase
{
    public RecommendProductsTests()
    {
        SeedAsync().GetAwaiter().GetResult();
    }

    private async Task SeedAsync()
    {
        await SeedProductAsync(101, [1, 0, 0, 0], price: 101_000);
        await SeedProductAsync(102, [.8f, .6f, 0, 0], price: 102_000, inStock: false);
        await SeedProductAsync(103, [0, 1, 0, 0], price: 103_000);
        await SeedProductAsync(104, [.99f, .14f, 0, 0], brand: "Bad", price: 104_000);
        await SeedProductAsync(105, [0, 0, 1, 0], price: 105_000, active: false);
    }

    private static long[] Ids(RecommendationResultDto r) => r.Products.Select(p => p.ProductId).ToArray();

    [Fact]
    public async Task TextOnly_RanksBySimilarity_AndDropsInactiveProducts()
    {
        var result = await RecommendAsync(filters: null);

        Assert.Equal(new long[] { 101, 104, 102, 103 }, Ids(result));
        Assert.Equal("TextOnly", result.Mode);
        Assert.Equal(new[] { 1, 2, 3, 4 }, result.Products.Select(p => p.Rank));
        Assert.Equal(4, result.TotalCount);
        Assert.All(result.Products, p => Assert.InRange(p.RelevanceScore, 0, 1));
        Assert.Equal(1.0, result.Products[0].RelevanceScore, 3);
        Assert.Equal("test-model", result.ModelId);
        Assert.Equal("v1", result.ModelVersion);
    }

    [Fact]
    public async Task ProductFacts_ComeFromTheCatalogue_AndImageUrlUsesThePublicId()
    {
        var result = await RecommendAsync();
        var first = result.Products[0];
        var image = await Db.ProductImages.AsNoTracking().SingleAsync(i => i.ProductId == 101);

        Assert.Equal("P101", first.Title);
        Assert.Equal(101_000m, first.Price);
        Assert.Equal("IRR", first.Currency);
        Assert.True(first.InStock);
        Assert.Equal($"/api/products/101/images/{image.PublicId}", first.ImageUrl);
    }

    [Fact]
    public async Task HardFilters_AreEnforced_InStockBrandAndPrice()
    {
        Assert.Equal(new long[] { 101, 104, 103 }, Ids(await RecommendAsync(filters: new RecommendationFilters(InStockOnly: true))));
        Assert.Equal(new long[] { 101, 102, 103 }, Ids(await RecommendAsync(filters: new RecommendationFilters(ExcludedBrands: ["bad"]))));
        Assert.Equal(new long[] { 102 }, Ids(await RecommendAsync(filters: new RecommendationFilters(MinPrice: 102_000, MaxPrice: 102_000))));
        Assert.Empty((await RecommendAsync(filters: new RecommendationFilters(Currency: "USD"))).Products);
    }

    [Fact]
    public async Task OtherModelVersionsAreNeverCompared()
    {
        await SeedProductAsync(106, [1, 0, 0, 0], modelVersion: "v0-old");

        Assert.DoesNotContain(106L, Ids(await RecommendAsync()));
    }

    [Fact]
    public async Task Pagination_SlicesTheRankedList()
    {
        var page2 = await RecommendAsync(page: 2, pageSize: 3);

        Assert.Equal(new long[] { 103 }, Ids(page2));
        Assert.Equal(4, page2.Products[0].Rank);
        Assert.Equal(2, page2.Page);
    }

    [Fact]
    public async Task ImageOnly_SearchesWithTheImageVector_AndSkipsTheLlm()
    {
        Embeddings.OnImage = () => [Dir(0, 0, 3f, 0, 0)];

        var result = await RecommendAsync(text: null, image: JpegBytes());

        Assert.Equal("ImageOnly", result.Mode);
        Assert.Equal(103, result.Products[0].ProductId);
        Assert.Equal(0, Embeddings.TextCalls);
        Assert.Equal(0, Extractor.Calls);   // image-only does not need requirements by default
    }

    [Fact]
    public async Task TextAndImage_FusesBothRankings()
    {
        Embeddings.OnImage = () => [Dir(0, 0, 3f, 0, 0)]; // image points at 103, text points at 101

        var result = await RecommendAsync(text: "q", image: JpegBytes());

        Assert.Equal("TextAndImage", result.Mode);
        Assert.Equal(4, result.Products.Count);
        Assert.Equal(new long[] { 101, 103 }, Ids(result).Take(2).Order().ToArray()); // each wins one list
        Assert.All(result.Products, p => Assert.InRange(p.RelevanceScore, 0, 1));
    }

    [Fact]
    public async Task RequirementsFromTheLlm_BecomeHardFilters()
    {
        Extractor.Result = SearchRequirements.Empty with { Summary = "s", MaxPrice = 103_000, InStockOnly = true };

        var result = await RecommendAsync();

        Assert.Equal(new long[] { 101, 103 }, Ids(result));
        Assert.Equal(103_000m, result.Requirements!.MaxPrice);
        Assert.Equal("q", Extractor.LastRequest!.QueryText); // the customer's words are not rewritten
    }

    [Fact]
    public async Task Rerank_ReordersShortlist_AddsExplanations_AndKeepsTheRestInOrder()
    {
        Reranker.OrderIds = [103, 101];

        var result = await RecommendAsync();

        Assert.True(result.UsedRerank);
        // The shortlist (size 3) is 101,104,102. The model answered with 103 (outside it, ignored) and 101.
        Assert.Equal(3, Reranker.LastRequest!.Candidates.Count);
        Assert.Equal(new long[] { 101, 104, 102 }, Reranker.LastRequest.Candidates.Select(c => c.ProductId));
        Assert.Equal(101, result.Products[0].ProductId);
        Assert.Equal("why 101", result.Products[0].Explanation);
        Assert.Equal(new[] { "colour" }, result.Products[0].UnverifiedAttributes);
        Assert.Null(result.Products[^1].Explanation);
    }

    [Fact]
    public async Task Rerank_CanChangeTheOrderOfTheShortlist()
    {
        Reranker.OrderIds = [102, 101];

        var result = await RecommendAsync();

        Assert.Equal(new long[] { 102, 101, 104, 103 }, Ids(result));
        Assert.Equal("why 102", result.Products[0].Explanation);
    }

    [Fact]
    public async Task LlmFailures_DegradeToPlainRetrieval_InsteadOfFailingTheRequest()
    {
        Extractor.Throw = true;
        Reranker.Throw = true;

        var result = await RecommendAsync();

        Assert.Equal(new long[] { 101, 104, 102, 103 }, Ids(result));
        Assert.False(result.UsedRerank);
        Assert.Contains(PipelineWarnings.RequirementsFailed, result.Warnings);
        Assert.Contains(PipelineWarnings.RerankFailed, result.Warnings);
        Assert.True((await Db.RecommendationRequests.AsNoTracking().SingleAsync()).Degraded);
    }

    [Fact]
    public async Task RerankReturningOnlyUnknownIds_KeepsRetrievalOrder()
    {
        Reranker.OrderIds = [9999];

        var result = await RecommendAsync();

        Assert.False(result.UsedRerank);
        Assert.Equal(new long[] { 101, 104, 102, 103 }, Ids(result));
    }

    [Fact]
    public async Task PagesBeyondTheShortlist_DoNotCallTheReranker()
    {
        await RecommendAsync(page: 2, pageSize: 3);

        Assert.Equal(0, Reranker.Calls);
    }

    [Fact]
    public async Task DisabledLlmSteps_AreNotCalled()
    {
        RecSettings.EnableRequirementsExtraction = false;
        RecSettings.EnableReranking = false;

        await RecommendAsync();

        Assert.Equal(0, Extractor.Calls);
        Assert.Equal(0, Reranker.Calls);
    }

    [Fact]
    public async Task WrongModelFromTheEmbeddingService_IsRejected()
    {
        Embeddings.OnText = _ => new EmbeddingResult(new float[] { 1, 0, 0, 0 }, "other-model", "v1", 4, 0);

        await Assert.ThrowsAsync<IndexingFailureException>(() => RecommendAsync());
        Assert.Equal(0, await Db.RecommendationRequests.CountAsync());
    }

    [Fact]
    public async Task EmbeddingOutage_FailsTheRequest_AndStoresNothing()
    {
        Embeddings.ExceptionToThrow = new EmbeddingProviderException("down", isTransient: true);

        await Assert.ThrowsAsync<EmbeddingProviderException>(() => RecommendAsync());
        Assert.Equal(0, await Db.RecommendationRequests.CountAsync());
    }

    [Fact]
    public async Task MinSimilarity_DropsWeakMatches()
    {
        RecSettings.MinSimilarity = 0.5;

        Assert.Equal(new long[] { 101, 104, 102 }, Ids(await RecommendAsync()));
    }

    [Fact]
    public async Task StoresHistory_WithoutTheCustomersImage()
    {
        Embeddings.OnImage = () => [Dir(0, 1f, 0, 0, 0)];

        var result = await RecommendAsync(text: "q", image: JpegBytes(), user: "alice");

        var row = await Db.RecommendationRequests.AsNoTracking().SingleAsync();
        Assert.Equal(RecommendationIds.Format(row.PublicId), result.QueryId);
        Assert.Equal("alice", row.RequestedBy);
        Assert.Equal("q", row.QueryText);
        Assert.True(row.HasImage);
        Assert.Equal(RecommendationMode.TextAndImage, row.Mode);
        Assert.Equal(result.Products.Count, row.ResultCount);
    }

    [Fact]
    public async Task GetRecommendation_ReturnsTheStoredResult_ToItsOwnerAndAdministrators()
    {
        var created = await RecommendAsync(user: "alice");

        var own = await Dispatcher.QueryAsync(new GetRecommendationQuery(created.QueryId, "alice", false));
        var admin = await Dispatcher.QueryAsync(new GetRecommendationQuery(created.QueryId, "bob", true));
        var stranger = await Dispatcher.QueryAsync(new GetRecommendationQuery(created.QueryId, "bob", false));
        var unknown = await Dispatcher.QueryAsync(new GetRecommendationQuery(RecommendationIds.Format(Guid.NewGuid()), "alice", true));
        var malformed = await Dispatcher.QueryAsync(new GetRecommendationQuery("nope", "alice", true));

        Assert.Equal(created.Products.Select(p => p.ProductId), own!.Products.Select(p => p.ProductId));
        Assert.Equal(created.Products[0].Price, own.Products[0].Price);
        Assert.NotNull(admin);
        Assert.Null(stranger);
        Assert.Null(unknown);
        Assert.Null(malformed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task EmptyRequest_IsRejected_BeforeAnyExternalCall(string? text)
    {
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(text: text));
        Assert.Equal(0, Embeddings.TextCalls);
        Assert.Equal(0, Extractor.Calls);
    }

    [Fact]
    public async Task InvalidInputs_AreRejected()
    {
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(text: new string('x', 1001)));
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(page: 0));
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(pageSize: 51));
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(filters: new RecommendationFilters(MinPrice: 5, MaxPrice: 1)));
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(filters: new RecommendationFilters(MaxPrice: -1)));
        Assert.Equal(0, Embeddings.TextCalls);
    }

    [Fact]
    public async Task Images_AreCheckedByContent_NotByDeclaredType()
    {
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(text: null, image: "<html>not an image</html>"u8.ToArray()));
        RecSettings.MaxQueryImageBytes = 4;
        await Assert.ThrowsAsync<RequestValidationException>(() => RecommendAsync(text: null, image: JpegBytes()));
    }
}

public class ProductImageServingTests : TestBase
{
    [Fact]
    public async Task ServesTheFile_ForTheRightProduct()
    {
        var image = await SeedProductAsync(101, [1, 0, 0, 0]);

        var file = await Dispatcher.QueryAsync(new GetProductImageQuery(101, image.PublicId));

        Assert.NotNull(file);
        Assert.Equal("image/jpeg", file.MimeType);
        await using var stream = file.Content;
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer);
        Assert.Equal(new byte[] { 1, 2, 3 }, buffer.ToArray());
    }

    [Fact]
    public async Task WrongProduct_UnknownId_Inactive_OrMissingFile_AreAllNotFound()
    {
        var image = await SeedProductAsync(101, [1, 0, 0, 0]);
        var inactive = await SeedProductAsync(102, [1, 0, 0, 0], imageActive: false);
        var noFile = await SeedProductAsync(103, [1, 0, 0, 0]);
        Storage.Files.Remove(noFile.RelativePath);

        Assert.Null(await Dispatcher.QueryAsync(new GetProductImageQuery(999, image.PublicId)));          // belongs to another product
        Assert.Null(await Dispatcher.QueryAsync(new GetProductImageQuery(101, Guid.NewGuid())));
        Assert.Null(await Dispatcher.QueryAsync(new GetProductImageQuery(102, inactive.PublicId)));
        Assert.Null(await Dispatcher.QueryAsync(new GetProductImageQuery(103, noFile.PublicId)));
    }
}
