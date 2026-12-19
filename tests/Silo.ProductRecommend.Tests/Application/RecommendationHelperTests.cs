using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Features.Recommendations;
using Silo.ProductRecommend.Application.Helpers;

namespace Silo.ProductRecommend.Tests.Application;

public class VectorMathTests
{
    [Fact]
    public void Normalize_ReturnsUnitVector()
    {
        var v = VectorMath.Normalize([3f, 4f]);
        Assert.Equal(new[] { 0.6f, 0.8f }, v, new FloatComparer());
        Assert.Equal(1f, VectorMath.Dot(v, v), 5);
    }

    [Theory]
    [InlineData(0f, 0f)]
    [InlineData(float.NaN, 1f)]
    [InlineData(float.PositiveInfinity, 1f)]
    public void Normalize_RejectsUnusableVectors(float a, float b) =>
        Assert.Throws<ArgumentException>(() => VectorMath.Normalize([a, b]));

    [Fact]
    public void Dot_RejectsDifferentLengths() =>
        Assert.Throws<ArgumentException>(() => VectorMath.Dot([1f], [1f, 2f]));

    [Fact]
    public void DotWithStored_MatchesDot_AndFlagsCorruptRows()
    {
        float[] stored = [3f, 4f];
        Assert.Equal(11f, VectorMath.DotWithStored([1f, 2f], VectorCodec.ToBytes(stored)), 5);
        Assert.True(float.IsNaN(VectorMath.DotWithStored([1f, 2f], new byte[5])));
    }

    private sealed class FloatComparer : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => Math.Abs(x - y) < 1e-5;
        public int GetHashCode(float obj) => 0;
    }
}

public class ImageSnifferTests
{
    [Fact]
    public void DetectsRealFormatsFromMagicBytes()
    {
        Assert.Equal("image/jpeg", ImageSniffer.Detect([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/png", ImageSniffer.Detect([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00]));
        Assert.Equal("image/webp", ImageSniffer.Detect("RIFF\0\0\0\0WEBPVP8 "u8));
    }

    [Theory]
    [InlineData("<html>")]
    [InlineData("GIF89a")]
    [InlineData("")]
    public void RejectsEverythingElse(string text) => Assert.Null(ImageSniffer.Detect(System.Text.Encoding.ASCII.GetBytes(text)));
}

public class ReciprocalRankFusionTests
{
    [Fact]
    public void ItemsRankedHighInBothListsWin()
    {
        var fused = ReciprocalRankFusion.Fuse([[1L, 2L, 3L], [3L, 1L, 4L]], 60);
        Assert.Equal(1, fused[0].Id); // rank 1 + rank 2
        Assert.Equal(3, fused[1].Id); // rank 3 + rank 1
    }

    [Fact]
    public void ScoreIsSumOfReciprocalRanks() =>
        Assert.Equal(1.0 / 61 + 1.0 / 62, ReciprocalRankFusion.Fuse([[7L, 8L], [8L]], 60).Single(x => x.Id == 8).Score, 10);

    [Fact]
    public void DuplicatesInOneListCountOnce() =>
        Assert.Equal(1.0 / 62, ReciprocalRankFusion.Fuse([[1L, 1L, 2L]], 60).Single(x => x.Id == 2).Score, 10);

    [Fact]
    public void TiesAreBrokenDeterministicallyById() =>
        Assert.Equal(new long[] { 1, 2 }, ReciprocalRankFusion.Fuse([[2L], [1L]], 60).Select(x => x.Id));
}

public class RankingMetricsTests
{
    private static readonly HashSet<long> Relevant = [1, 2];

    [Fact]
    public void Recall_Precision()
    {
        Assert.Equal(1.0, RankingMetrics.RecallAtK(Relevant, [1L, 9L, 2L], 3));
        Assert.Equal(0.5, RankingMetrics.RecallAtK(Relevant, [1L, 9L, 8L], 3));
        Assert.Equal(0.5, RankingMetrics.PrecisionAtK(Relevant, [1L, 9L, 2L, 8L], 4));
    }

    [Fact]
    public void Ndcg_IsOneForPerfectOrderAndLowerOtherwise()
    {
        Assert.Equal(1.0, RankingMetrics.NdcgAtK(Relevant, [1L, 2L, 9L], 3), 10);
        Assert.True(RankingMetrics.NdcgAtK(Relevant, [9L, 1L, 2L], 3) < 1.0);
        Assert.Equal(0.0, RankingMetrics.NdcgAtK(Relevant, [9L, 8L], 2));
    }

    [Fact]
    public void DegenerateInputsGiveZero()
    {
        Assert.Equal(0, RankingMetrics.RecallAtK(new HashSet<long>(), [1L], 3));
        Assert.Equal(0, RankingMetrics.PrecisionAtK(Relevant, [1L], 0));
        Assert.Equal(0, RankingMetrics.NdcgAtK(new HashSet<long>(), [1L], 3));
    }

    [Fact]
    public void Percentile_UsesNearestRank()
    {
        Assert.Equal(30, RankingMetrics.Percentile([10, 20, 30, 40, 50], 50));
        Assert.Equal(50, RankingMetrics.Percentile([10, 20, 30, 40, 50], 95));
        Assert.Equal(10, RankingMetrics.Percentile([10], 99));
        Assert.Equal(0, RankingMetrics.Percentile([], 95));
    }
}

public class FilterTests
{
    [Fact]
    public void IsSatisfiedBy_ChecksEveryConstraint()
    {
        var f = new RecommendationFilters(MinPrice: 10, MaxPrice: 100, Currency: "usd", InStockOnly: true, ExcludedBrands: ["Bad"]);

        Assert.True(f.IsSatisfiedBy(50, "USD", true, "Good"));
        Assert.False(f.IsSatisfiedBy(5, "USD", true, "Good"));
        Assert.False(f.IsSatisfiedBy(500, "USD", true, "Good"));
        Assert.False(f.IsSatisfiedBy(null, "USD", true, "Good"));      // unknown price cannot satisfy a price limit
        Assert.False(f.IsSatisfiedBy(50, "EUR", true, "Good"));
        Assert.False(f.IsSatisfiedBy(50, "USD", false, "Good"));
        Assert.False(f.IsSatisfiedBy(50, "USD", true, "bad"));          // case-insensitive brand
        Assert.True(f.IsSatisfiedBy(50, "USD", true, null));
    }

    [Fact]
    public void Merge_ExplicitValuesWin_AndConstraintsAreUnioned()
    {
        var requirements = SearchRequirements.Empty with
        {
            MaxPrice = 50, MinPrice = 10, TargetPrice = 20, Currency = "IRR", InStockOnly = true, ExcludedBrands = ["a", "B"]
        };

        var merged = FilterMerger.Merge(new RecommendationFilters(MaxPrice: 100, ExcludedBrands: ["A"]), requirements);

        Assert.Equal(100, merged.MaxPrice);   // explicit wins
        Assert.Equal(10, merged.MinPrice);    // filled from the LLM
        Assert.Equal("IRR", merged.Currency);
        Assert.True(merged.InStockOnly);
        Assert.Equal(2, merged.Excluded.Count); // "A" and "a" are the same brand
    }

    [Fact]
    public void Merge_WithoutRequirements_ReturnsTheExplicitFilters()
    {
        var explicitFilters = new RecommendationFilters(MaxPrice: 5);
        Assert.Same(explicitFilters, FilterMerger.Merge(explicitFilters, null));
    }
}

public class SearchRequirementsParserTests
{
    [Fact]
    public void ParsesJsonWrappedInProseAndFences()
    {
        var r = SearchRequirementsParser.Parse("""
            Sure! Here you go:
            ```json
            {"summary":"black running shoes","maxPrice":"3000000","preferredBrands":["Nike","nike"],"inStockOnly":true,"language":"fa"}
            ```
            """);

        Assert.Equal("black running shoes", r.Summary);
        Assert.Equal(3000000m, r.MaxPrice);
        Assert.Single(r.PreferredBrands);
        Assert.True(r.InStockOnly);
        Assert.Equal("fa", r.Language);
    }

    [Fact]
    public void ContradictoryPriceBounds_DropTheMinimum()
    {
        var r = SearchRequirementsParser.Parse("""{"maxPrice":100,"minPrice":500}""");
        Assert.Equal(100m, r.MaxPrice);
        Assert.Null(r.MinPrice);
    }

    [Theory]
    [InlineData("""{"maxPrice":-5}""")]
    [InlineData("""{"maxPrice":"abc"}""")]
    [InlineData("""{"maxPrice":null}""")]
    public void InvalidPrices_AreIgnored(string json) => Assert.Null(SearchRequirementsParser.Parse(json).MaxPrice);

    [Fact]
    public void LongValuesAreClamped_AndListsAreBounded()
    {
        var many = string.Join(",", Enumerable.Range(0, 40).Select(i => $"\"a{i}\""));
        var r = SearchRequirementsParser.Parse($$"""{"summary":"{{new string('x', 900)}}","attributes":[{{many}}]}""");

        Assert.Equal(500, r.Summary.Length);
        Assert.Equal(15, r.Attributes.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no json here")]
    [InlineData("{ broken")]
    public void NoUsableJson_Throws(string reply) => Assert.Throws<LlmOutputException>(() => SearchRequirementsParser.Parse(reply));
}

public class RerankResultParserTests
{
    private static readonly HashSet<long> Allowed = [1, 2, 3];

    [Fact]
    public void DropsHallucinatedIdsAndDuplicates_AcceptsStringIds()
    {
        var result = RerankResultParser.Parse(
            """{"ranking":[{"productId":2,"explanation":"x"},{"productId":999},{"productId":"1"},{"productId":2}]}""", Allowed);

        Assert.Equal(new long[] { 2, 1 }, result.Ordered.Select(i => i.ProductId));
        Assert.Equal("x", result.Ordered[0].Explanation);
    }

    [Theory]
    [InlineData("""{"ranking":[{"productId":5}]}""")]
    [InlineData("""{"ranking":[]}""")]
    [InlineData("""{"other":1}""")]
    [InlineData("nothing")]
    public void NothingValid_Throws(string reply) => Assert.Throws<LlmOutputException>(() => RerankResultParser.Parse(reply, Allowed));
}

public class RecommendationIdsTests
{
    [Fact]
    public void RoundTrips()
    {
        var id = Guid.NewGuid();
        Assert.True(RecommendationIds.TryParse(RecommendationIds.Format(id), out var parsed));
        Assert.Equal(id, parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("rec-")]
    [InlineData("rec-notaguid")]
    [InlineData("12345")]
    public void RejectsMalformedIds(string? value) => Assert.False(RecommendationIds.TryParse(value, out _));
}
