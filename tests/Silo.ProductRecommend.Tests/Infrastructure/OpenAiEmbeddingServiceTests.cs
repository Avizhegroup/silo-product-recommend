using System.Net;
using System.Text.Json;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.Options;
using Silo.ProductRecommend.Tests.Support;

namespace Silo.ProductRecommend.Tests.Infrastructure;

/// <summary>The real OpenAI .NET SDK client with its HTTP transport replaced by a stub (no network).</summary>
public class OpenAiEmbeddingServiceTests
{
    private const string TwoVectors =
        """{"data":[{"index":1,"embedding":[0,3,4]},{"index":0,"embedding":[3,4,0]}],"model":"anything","usage":{}}""";

    private static EmbeddingOptions Options(int dims = 3) => new()
    {
        Model = "vendor/embed-model", ModelVersion = "v7", Dimensions = dims, MaxImageBytes = 1024
    };

    private static OpenAiMultimodalEmbeddingService Create(StubHttpHandler handler, EmbeddingOptions? options = null)
    {
        var router = new AiRouterOptions { BaseAddress = "https://router.test/v1", ApiKey = "key-123", MaxRetries = 0, TimeoutSeconds = 10 };
        var client = OpenAiClientFactory.Create(router, new HttpClient(handler));
        options ??= Options();
        return new OpenAiMultimodalEmbeddingService(client, options, new EmbeddingGate(options.MaxConcurrency));
    }

    private static MemoryStream Image(int length = 5) => new(Enumerable.Range(1, length).Select(i => (byte)i).ToArray());

    private static StubHttpHandler Responding(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(_ => StubHttpHandler.Json(json, status));

    [Fact]
    public async Task TextQuery_SendsTheDocumentedRequest_AndNormalisesTheVector()
    {
        var handler = Responding("""{"data":[{"index":0,"embedding":[3,4,0]}]}""");

        var result = await Create(handler).EmbedTextQueryAsync("کفش ورزشی", default);

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("/v1/embeddings", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("key-123", handler.LastRequest.Headers.Authorization.Parameter);

        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        Assert.Equal("vendor/embed-model", root.GetProperty("model").GetString());
        Assert.Equal("کفش ورزشی", root.GetProperty("input").GetString());
        Assert.Equal(3, root.GetProperty("dimensions").GetInt32());
        Assert.Equal("query", root.GetProperty("input_type").GetString());
        Assert.Equal("float", root.GetProperty("encoding_format").GetString());

        Assert.Equal(new[] { 0.6f, 0.8f, 0f }, result.Vector.ToArray());
        Assert.Equal("vendor/embed-model", result.Model);   // identity comes from configuration, not from the router's reply
        Assert.Equal("v7", result.ModelVersion);
        Assert.Equal(3, result.Dimensions);
        Assert.Equal(0, result.ChunkIndex);
    }

    [Fact]
    public async Task Image_IsSentAsADataUrlInsideAMultimodalInput()
    {
        var handler = Responding("""{"data":[{"index":0,"embedding":[1,0,0]}]}""");

        var results = await Create(handler).EmbedImageAsync(Image(), "image/png", default);

        using var body = JsonDocument.Parse(handler.LastBody!);
        var root = body.RootElement;
        var part = root.GetProperty("input")[0].GetProperty("content")[0];
        Assert.Equal("image_url", part.GetProperty("type").GetString());
        Assert.Equal("data:image/png;base64," + Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 }),
            part.GetProperty("image_url").GetProperty("url").GetString());
        Assert.Equal("document", root.GetProperty("input_type").GetString());
        Assert.Equal(3, root.GetProperty("dimensions").GetInt32());
        Assert.Single(results);
    }

    [Fact]
    public async Task EmptyInputTypeConfiguration_OmitsTheField()
    {
        var handler = Responding("""{"data":[{"index":0,"embedding":[1,0,0]}]}""");
        var options = Options();
        options.ImageInputType = "";
        options.QueryInputType = "";
        var service = Create(handler, options);

        await service.EmbedTextQueryAsync("x", default);
        Assert.False(JsonDocument.Parse(handler.LastBody!).RootElement.TryGetProperty("input_type", out _));

        await service.EmbedImageAsync(Image(), "image/png", default);
        Assert.False(JsonDocument.Parse(handler.LastBody!).RootElement.TryGetProperty("input_type", out _));
    }

    [Fact]
    public async Task Results_AreSortedByIndex_AndEveryVectorIsUnitLength()
    {
        var results = await Create(Responding(TwoVectors)).EmbedImageAsync(Image(), "image/png", default);

        Assert.Equal(new int?[] { 0, 1 }, results.Select(r => r.ChunkIndex));
        Assert.Equal(new[] { 0.6f, 0.8f, 0f }, results[0].Vector.ToArray());
        Assert.All(results, r => Assert.Equal(1.0, Math.Sqrt(r.Vector.ToArray().Sum(v => (double)v * v)), 5));
    }

    [Fact]
    public async Task Base64Float32Vectors_AreDecoded()
    {
        var raw = new byte[12];
        BitConverter.GetBytes(3f).CopyTo(raw, 0);
        BitConverter.GetBytes(4f).CopyTo(raw, 4);
        var handler = Responding($$"""{"data":[{"index":0,"embedding":"{{Convert.ToBase64String(raw)}}"}]}""");

        var result = await Create(handler).EmbedTextQueryAsync("x", default);

        Assert.Equal(new[] { 0.6f, 0.8f, 0f }, result.Vector.ToArray());
    }

    [Fact]
    public async Task Base64Int8Vectors_AreDecoded_UsingTheConfiguredDimensions()
    {
        var handler = Responding($$"""{"data":[{"index":0,"embedding":"{{Convert.ToBase64String(new byte[] { 3, 4, 0 })}}"}]}""");

        var result = await Create(handler).EmbedTextQueryAsync("x", default);

        Assert.Equal(new[] { 0.6f, 0.8f, 0f }, result.Vector.ToArray());
    }

    [Fact]
    public async Task Base64WithAnUnexpectedLength_IsRejected()
    {
        var handler = Responding($$"""{"data":[{"index":0,"embedding":"{{Convert.ToBase64String(new byte[7])}}"}]}""");

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedTextQueryAsync("x", default));
        Assert.False(ex.IsTransient);
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task RetryableStatusCodes_AreTransient(HttpStatusCode status)
    {
        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            Create(Responding("{}", status)).EmbedImageAsync(Image(), "image/png", default));

        Assert.True(ex.IsTransient);
        Assert.Contains(((int)status).ToString(), ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task ClientErrors_ArePermanent(HttpStatusCode status)
    {
        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            Create(Responding("{}", status)).EmbedImageAsync(Image(), "image/png", default));

        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task ErrorBodies_AreNeverIncludedInTheException()
    {
        var handler = Responding("""{"error":"customer-secret-data"}""", HttpStatusCode.BadRequest);

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedTextQueryAsync("x", default));

        Assert.DoesNotContain("customer-secret-data", ex.Message);
        Assert.DoesNotContain("customer-secret-data", ex.ToString().Split("--->")[0]);
    }

    [Fact]
    public async Task NetworkFailure_IsTransient()
    {
        var handler = new StubHttpHandler(_ => throw new HttpRequestException("connection reset"));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedTextQueryAsync("x", default));

        Assert.True(ex.IsTransient);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"data":[]}""")]
    [InlineData("""{"data":[{"index":0}]}""")]
    [InlineData("""{"data":[{"index":0,"embedding":[1,"x",3]}]}""")]
    [InlineData("""{"data":[{"index":0,"embedding":[0,0,0]}]}""")]
    [InlineData("""{"data":[{"index":0,"embedding":{}}]}""")]
    public async Task MalformedEmptyOrUnusableResponses_ArePermanent(string body)
    {
        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(Responding(body)).EmbedTextQueryAsync("x", default));

        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task TextQuery_WithSeveralVectors_IsRejected() =>
        await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(Responding(TwoVectors)).EmbedTextQueryAsync("x", default));

    [Fact]
    public async Task OversizedImage_IsRejected_WithoutCallingTheRouter()
    {
        var handler = Responding(TwoVectors);

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            Create(handler, new EmbeddingOptions { Model = "m", ModelVersion = "v", Dimensions = 3, MaxImageBytes = 10 })
                .EmbedImageAsync(Image(11), "image/png", default));

        Assert.False(ex.IsTransient);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task BlankText_IsRejected_WithoutCallingTheRouter()
    {
        var handler = Responding(TwoVectors);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => Create(handler).EmbedTextQueryAsync("  ", default));
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task CallerCancellation_IsNotConvertedIntoAProviderError()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(Responding(TwoVectors)).EmbedTextQueryAsync("x", cts.Token));
    }

    [Fact]
    public void DefaultOptions_MatchTheChosenModel()
    {
        var defaults = new EmbeddingOptions();

        Assert.Equal("perplexity/pplx-embed-v2-context-9b", defaults.Model);
        Assert.Equal(1024, defaults.Dimensions);
        Assert.Empty(defaults.Validate());
    }
}

public class ConcurrencyGateTests
{
    [Fact]
    public async Task NeverRunsMoreThanTheConfiguredNumberOfCallsAtOnce()
    {
        using var gate = new LlmGate(2);
        var running = 0;
        var peak = 0;

        var tasks = Enumerable.Range(0, 8).Select(_ => gate.RunAsync(async () =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref peak, now);
            await Task.Delay(20);
            Interlocked.Decrement(ref running);
            return 1;
        }, default));

        Assert.Equal(8, (await Task.WhenAll(tasks)).Sum());
        Assert.Equal(2, peak);
    }

    [Fact]
    public async Task ReleasesThePermit_WhenTheWorkFails()
    {
        using var gate = new EmbeddingGate(1);

        await Assert.ThrowsAsync<InvalidOperationException>(() => gate.RunAsync<int>(() => throw new InvalidOperationException(), default));

        Assert.Equal(7, await gate.RunAsync(() => Task.FromResult(7), default)); // would hang if the permit leaked
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)))
        {
            if (Interlocked.CompareExchange(ref target, value, current) == current) return;
        }
    }
}
