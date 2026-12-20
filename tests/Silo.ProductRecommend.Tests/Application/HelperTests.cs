using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Tests.Application;

public class BackoffCalculatorTests
{
    private static readonly TimeSpan Base = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan Max = TimeSpan.FromMinutes(10);

    [Theory]
    [InlineData(1, 30)]
    [InlineData(2, 60)]
    [InlineData(3, 120)]
    [InlineData(0, 30)]
    public void GrowsExponentially(int attempt, int expectedSeconds) =>
        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), BackoffCalculator.Compute(attempt, Base, Max));

    [Theory]
    [InlineData(10)]
    [InlineData(1000)]
    public void IsCapped(int attempt) =>
        Assert.Equal(Max, BackoffCalculator.Compute(attempt, Base, Max));
}

public class VectorCodecTests
{
    [Fact]
    public void RoundTrips()
    {
        float[] v = [1.5f, -2f, 0f, 3.25f, float.MaxValue];
        var bytes = VectorCodec.ToBytes(v);
        Assert.Equal(v.Length * 4, bytes.Length);
        Assert.Equal(v, VectorCodec.ToFloats(bytes));
    }

    [Fact]
    public void UsesLittleEndian() =>
        Assert.Equal(new byte[] { 0x00, 0x00, 0x80, 0x3F }, VectorCodec.ToBytes([1f]));

    [Fact]
    public void RejectsPartialFloat() =>
        Assert.Throws<ArgumentException>(() => VectorCodec.ToFloats(new byte[5]));
}

public class ImageRulesTests
{
    [Theory]
    [InlineData("10001/original-01.jpg")]
    [InlineData("a.png")]
    public void AcceptsRelativePaths(string path) => ImageRules.ValidateRelativePath(path);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("../secret")]
    [InlineData("a/../b")]
    [InlineData("/etc/passwd")]
    [InlineData("a\\b")]
    [InlineData("C:/x.jpg")]
    [InlineData("a//b.jpg")]
    [InlineData("./a.jpg")]
    public void RejectsUnsafePaths(string path) =>
        Assert.Throws<RequestValidationException>(() => ImageRules.ValidateRelativePath(path));

    [Fact]
    public void RejectsTooLongPath() =>
        Assert.Throws<RequestValidationException>(() => ImageRules.ValidateRelativePath(new string('a', 501)));

    [Fact]
    public void Sha256Validation()
    {
        Assert.True(ImageRules.IsValidSha256(new string('a', 64)));
        Assert.True(ImageRules.IsValidSha256(new string('F', 64)));
        Assert.False(ImageRules.IsValidSha256(new string('a', 63)));
        Assert.False(ImageRules.IsValidSha256(new string('g', 64)));
        Assert.False(ImageRules.IsValidSha256(null));
    }
}

public class ContentHasherTests
{
    [Fact]
    public async Task ComputesKnownSha256()
    {
        using var stream = new MemoryStream("abc"u8.ToArray());
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            await ContentHasher.ComputeSha256HexAsync(stream));
    }
}

public class EmbeddingValidatorTests
{
    private static readonly IndexingSettings Settings = new() { ModelId = "m", ModelVersion = "1", ExpectedDimensions = 3 };

    private static EmbeddingResult R(string model = "m", string version = "1", int dims = 3, int length = 3, int? chunk = 0, float value = 1f) =>
        new(Enumerable.Repeat(value, length).ToArray(), model, version, dims, chunk);

    [Fact]
    public void AcceptsConsistentVectors() =>
        Assert.Equal(2, EmbeddingValidator.Validate([R(chunk: 0), R(chunk: 1)], Settings).Count);

    [Fact]
    public void UsesPositionWhenChunkIndexMissing() =>
        Assert.Equal(new[] { 0, 1 }, EmbeddingValidator.Validate([R(chunk: null), R(chunk: null)], Settings).Select(v => v.ChunkIndex));

    [Fact]
    public void ModelComparisonIgnoresCase() =>
        Assert.Single(EmbeddingValidator.Validate([R(model: "M")], Settings));

    public static TheoryData<string, IReadOnlyList<EmbeddingResult>> Invalid => new()
    {
        { "empty", [] },
        { "wrong model", [R(model: "other")] },
        { "wrong version", [R(version: "2")] },
        { "declared dims", [R(dims: 4)] },
        { "actual length", [R(length: 2)] },
        { "NaN", [R(value: float.NaN)] },
        { "infinity", [R(value: float.PositiveInfinity)] },
        { "duplicate chunk", [R(chunk: 0), R(chunk: 0)] },
        { "negative chunk", [R(chunk: -1)] }
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void RejectsInconsistentVectorsAsPermanentFailure(string _, IReadOnlyList<EmbeddingResult> results)
    {
        var ex = Assert.Throws<IndexingFailureException>(() => EmbeddingValidator.Validate(results, Settings));
        Assert.False(ex.IsTransient);
    }

    [Fact]
    public void RejectsNull() =>
        Assert.Throws<IndexingFailureException>(() => EmbeddingValidator.Validate(null, Settings));
}

public class IndexingSettingsTests
{
    [Fact]
    public void DefaultsAreInvalidUntilModelIsConfigured() =>
        Assert.True(new IndexingSettings().Validate().Count >= 3);

    [Fact]
    public void NegativeScanInterval_IsReported() =>
        Assert.Contains(new IndexingSettings { ModelId = "m", ModelVersion = "1", ExpectedDimensions = 8, ScanInterval = TimeSpan.FromMinutes(-1) }.Validate(),
            p => p.Contains("ScanInterval"));

    [Fact]
    public void ZeroScanInterval_MeansStartupOnly_AndIsValid() =>
        Assert.Empty(new IndexingSettings { ModelId = "m", ModelVersion = "1", ExpectedDimensions = 8, ScanInterval = TimeSpan.Zero }.Validate());

    [Fact]
    public void ConfiguredSettingsAreValid() =>
        Assert.Empty(new IndexingSettings { ModelId = "m", ModelVersion = "1", ExpectedDimensions = 8 }.Validate());
}
