using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.Embeddings;

/// <summary>
/// Typed-HttpClient adapter for a multimodal embedding provider.
/// <para>
/// PROVISIONAL CONTRACT. Issue #1 (section 5.2, phase 2 gate) says the real provider API for the chosen model is not
/// verified yet. The JSON below is an application-owned placeholder; when the provider is confirmed, only the
/// private request/response records and <see cref="MapResponse"/> need to change - the port, the worker and the
/// tests stay the same.
/// </para>
/// <code>
/// POST {BaseAddress}/embeddings
/// { "model": "...", "type": "image" | "query", "text": "...", "image": { "content_type": "image/png", "data": "&lt;base64&gt;" } }
/// 200 { "model": "...", "model_version": "...", "dimensions": 2048, "embeddings": [ { "chunk_index": 0, "vector": [ ... ] } ] }
/// </code>
/// </summary>
public sealed class HttpMultimodalEmbeddingService(IHttpClientFactory httpClientFactory, IOptions<EmbeddingProviderOptions> options)
    : IMultimodalEmbeddingService
{
    public const string HttpClientName = nameof(HttpMultimodalEmbeddingService);

    public async Task<EmbeddingResult> EmbedTextQueryAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var request = new EmbeddingRequest(options.Value.Model, "query", text, null);
        var results = await SendAsync(request, cancellationToken);
        return results.Count == 1
            ? results[0]
            : throw new EmbeddingProviderException("Provider returned an unexpected number of query vectors.", isTransient: false);
    }

    public async Task<IReadOnlyList<EmbeddingResult>> EmbedImageAsync(Stream image, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        var bytes = await ReadBoundedAsync(image, options.Value.MaxImageBytes, cancellationToken);
        var request = new EmbeddingRequest(options.Value.Model, "image", null,
            new ImagePayload(contentType, Convert.ToBase64String(bytes)));
        return await SendAsync(request, cancellationToken);
    }

    private async Task<IReadOnlyList<EmbeddingResult>> SendAsync(EmbeddingRequest request, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);

        HttpResponseMessage response;
        try
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, "embeddings") { Content = JsonContent.Create(request) };
            if (!string.IsNullOrEmpty(options.Value.ApiKey))
            {
                message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", options.Value.ApiKey);
            }

            response = await client.SendAsync(message, ct);
        }
        catch (HttpRequestException ex)
        {
            throw new EmbeddingProviderException("Embedding provider is unreachable.", isTransient: true, ex);
        }
        catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new EmbeddingProviderException("Embedding provider timed out.", isTransient: true, ex);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                // Only the status code is kept: bodies may echo customer data.
                throw new EmbeddingProviderException(
                    $"Embedding provider returned HTTP {(int)response.StatusCode}.", IsTransient(response.StatusCode));
            }

            EmbeddingResponse? payload;
            try
            {
                payload = await response.Content.ReadFromJsonAsync<EmbeddingResponse>(ct);
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new EmbeddingProviderException("Embedding provider returned malformed JSON.", isTransient: false, ex);
            }

            return MapResponse(payload);
        }
    }

    private static IReadOnlyList<EmbeddingResult> MapResponse(EmbeddingResponse? payload)
    {
        if (payload?.Embeddings is null || payload.Embeddings.Count == 0 || string.IsNullOrWhiteSpace(payload.Model))
        {
            throw new EmbeddingProviderException("Embedding provider returned an empty response.", isTransient: false);
        }

        return payload.Embeddings
            .Select(e => new EmbeddingResult(
                e.Vector ?? [],
                payload.Model,
                payload.ModelVersion ?? string.Empty,
                payload.Dimensions,
                e.ChunkIndex))
            .ToList();
    }

    private static bool IsTransient(HttpStatusCode status) =>
        status is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests || (int)status >= 500;

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                throw new EmbeddingProviderException("Image exceeds the maximum allowed size.", isTransient: false);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private sealed record EmbeddingRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("text")] string? Text,
        [property: JsonPropertyName("image")] ImagePayload? Image);

    private sealed record ImagePayload(
        [property: JsonPropertyName("content_type")] string ContentType,
        [property: JsonPropertyName("data")] string Data);

    private sealed class EmbeddingResponse
    {
        [JsonPropertyName("model")] public string? Model { get; set; }
        [JsonPropertyName("model_version")] public string? ModelVersion { get; set; }
        [JsonPropertyName("dimensions")] public int Dimensions { get; set; }
        [JsonPropertyName("embeddings")] public List<EmbeddingItem>? Embeddings { get; set; }
    }

    private sealed class EmbeddingItem
    {
        [JsonPropertyName("chunk_index")] public int? ChunkIndex { get; set; }
        [JsonPropertyName("vector")] public float[]? Vector { get; set; }
    }
}
