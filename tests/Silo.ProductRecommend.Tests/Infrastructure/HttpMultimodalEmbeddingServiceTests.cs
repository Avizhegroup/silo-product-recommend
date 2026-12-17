using System.Net;
using System.Text;
using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Tests.Infrastructure;

/// <summary>No real network: a stub HttpMessageHandler plays the provider.</summary>
public class HttpMultimodalEmbeddingServiceTests
{
    private sealed class StubHandler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public string? LastBody { get; private set; }
        public HttpRequestMessage? LastRequest { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return await respond(request);
        }
    }

    private sealed class StubFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false) { BaseAddress = new Uri("https://embed.test/") };
    }

    private static HttpResponseMessage Json(string json, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private const string TwoChunks =
        """{"model":"m","model_version":"1","dimensions":3,"embeddings":[{"chunk_index":0,"vector":[1,2,3]},{"chunk_index":1,"vector":[4,5,6]}]}""";

    private static HttpMultimodalEmbeddingService Create(StubHandler handler, int maxImageBytes = 1024) =>
        new(new StubFactory(handler), Options.Create(new EmbeddingProviderOptions { Model = "m", ApiKey = "key-123", MaxImageBytes = maxImageBytes }));

    private static MemoryStream Image(int length = 5) => new(Enumerable.Range(1, length).Select(i => (byte)i).ToArray());

    [Fact]
    public async Task Image_IsSentAsBase64_WithBearerToken_AndResponseIsMapped()
    {
        var handler = new StubHandler(_ => Task.FromResult(Json(TwoChunks)));

        var results = await Create(handler).EmbedImageAsync(Image(), "image/png", default);

        Assert.Equal(2, results.Count);
        Assert.Equal("m", results[0].Model);
        Assert.Equal("1", results[0].ModelVersion);
        Assert.Equal(3, results[0].Dimensions);
        Assert.Equal(new[] { 4f, 5f, 6f }, results[1].Vector.ToArray());
        Assert.Equal(1, results[1].ChunkIndex);

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("/embeddings", handler.LastRequest.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization!.Scheme);
        Assert.Equal("key-123", handler.LastRequest.Headers.Authorization.Parameter);
        Assert.Contains("\"type\":\"image\"", handler.LastBody);
        Assert.Contains("\"content_type\":\"image/png\"", handler.LastBody);
        Assert.Contains(Convert.ToBase64String(new byte[] { 1, 2, 3, 4, 5 }), handler.LastBody);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task RetryableStatusCodes_AreTransient(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => Task.FromResult(Json("{}", status)));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.True(ex.IsTransient);
        Assert.Contains(((int)status).ToString(), ex.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.UnprocessableEntity)]
    public async Task ClientErrors_ArePermanent(HttpStatusCode status)
    {
        var handler = new StubHandler(_ => Task.FromResult(Json("{}", status)));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task ErrorBodies_AreNeverIncludedInTheMessage()
    {
        var handler = new StubHandler(_ => Task.FromResult(Json("""{"error":"customer-secret-data"}""", HttpStatusCode.BadRequest)));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.DoesNotContain("customer-secret-data", ex.Message);
    }

    [Fact]
    public async Task NetworkFailure_IsTransient()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("connection reset"));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task Timeout_IsTransient()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("timeout"));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.True(ex.IsTransient);
    }

    [Fact]
    public async Task CallerCancellation_IsNotConvertedIntoAProviderError()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var handler = new StubHandler(_ => throw new TaskCanceledException());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", cts.Token));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"model":"m","embeddings":[]}""")]
    [InlineData("""{"embeddings":[{"vector":[1]}]}""")]
    public async Task MalformedOrEmptyResponses_ArePermanent(string body)
    {
        var handler = new StubHandler(_ => Task.FromResult(Json(body)));

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedImageAsync(Image(), "image/png", default));

        Assert.False(ex.IsTransient);
    }

    [Fact]
    public async Task OversizedImage_IsRejectedWithoutCallingTheProvider()
    {
        var called = false;
        var handler = new StubHandler(_ => { called = true; return Task.FromResult(Json(TwoChunks)); });

        var ex = await Assert.ThrowsAsync<EmbeddingProviderException>(() =>
            Create(handler, maxImageBytes: 10).EmbedImageAsync(Image(11), "image/png", default));

        Assert.False(ex.IsTransient);
        Assert.False(called);
    }

    [Fact]
    public async Task TextQuery_ReturnsASingleVector()
    {
        var handler = new StubHandler(_ => Task.FromResult(
            Json("""{"model":"m","model_version":"1","dimensions":3,"embeddings":[{"vector":[1,2,3]}]}""")));

        var result = await Create(handler).EmbedTextQueryAsync("کفش ورزشی", default);

        Assert.Equal(3, result.Vector.Length);
        Assert.Contains("\"type\":\"query\"", handler.LastBody);
    }

    [Fact]
    public async Task TextQuery_WithSeveralVectors_IsRejected()
    {
        var handler = new StubHandler(_ => Task.FromResult(Json(TwoChunks)));

        await Assert.ThrowsAsync<EmbeddingProviderException>(() => Create(handler).EmbedTextQueryAsync("shoes", default));
    }

    [Fact]
    public async Task TextQuery_RejectsBlankText() =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            Create(new StubHandler(_ => Task.FromResult(Json(TwoChunks)))).EmbedTextQueryAsync("  ", default));
}
