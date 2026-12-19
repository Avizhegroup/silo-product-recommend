using System.ClientModel;
using System.ClientModel.Primitives;
using System.Text.Json;
using OpenAI;
using OpenAI.Embeddings;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.Embeddings;

/// <summary>
/// Embeddings through the OpenAI .NET SDK against the configured router (<c>POST {BaseAddress}/embeddings</c>).
/// <para>
/// The SDK's typed API only models text input, so the request is sent with the SDK's protocol method
/// (<see cref="EmbeddingClient.GenerateEmbeddingsAsync(BinaryContent, RequestOptions)"/>) and a hand-built JSON body:
/// </para>
/// <code>
/// text : { "model", "input": "...", "dimensions": 1024, "input_type": "query",    "encoding_format": "float" }
/// image: { "model", "input": [ { "content": [ { "type": "image_url", "image_url": { "url": "data:image/png;base64,..." } } ] } ],
///          "dimensions": 1024, "input_type": "document", "encoding_format": "float" }
/// </code>
/// Every returned vector is L2-normalised here, so stored vectors and query vectors share one definition and the
/// search can use a plain dot product as cosine similarity.
/// </summary>
public sealed class OpenAiMultimodalEmbeddingService(OpenAIClient client, EmbeddingOptions options, EmbeddingGate gate)
    : IMultimodalEmbeddingService
{
    private readonly EmbeddingClient _embeddings = client.GetEmbeddingClient(options.Model);

    public async Task<EmbeddingResult> EmbedTextQueryAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);

        var body = BuildBody(text, options.QueryInputType);
        var results = await SendAsync(body, cancellationToken);
        return results.Count == 1
            ? results[0]
            : throw new EmbeddingProviderException("Router returned an unexpected number of query vectors.", isTransient: false);
    }

    public async Task<IReadOnlyList<EmbeddingResult>> EmbedImageAsync(Stream image, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);

        var bytes = await ReadBoundedAsync(image, options.MaxImageBytes, cancellationToken);
        var dataUrl = $"data:{contentType};base64,{Convert.ToBase64String(bytes)}";
        var input = new[]
        {
            new Dictionary<string, object?>
            {
                ["content"] = new object[]
                {
                    new Dictionary<string, object?>
                    {
                        ["type"] = "image_url",
                        ["image_url"] = new Dictionary<string, object?> { ["url"] = dataUrl }
                    }
                }
            }
        };

        return await SendAsync(BuildBody(input, options.ImageInputType), cancellationToken);
    }

    private string BuildBody(object input, string? inputType)
    {
        var body = new Dictionary<string, object?>
        {
            ["model"] = options.Model,
            ["input"] = input,
            ["dimensions"] = options.Dimensions,
            ["encoding_format"] = "float"
        };

        if (!string.IsNullOrWhiteSpace(inputType)) body["input_type"] = inputType;
        return JsonSerializer.Serialize(body);
    }

    private Task<IReadOnlyList<EmbeddingResult>> SendAsync(string json, CancellationToken ct) =>
        gate.RunAsync(async () =>
        {
            BinaryData responseBody;
            try
            {
                ClientResult result = await _embeddings.GenerateEmbeddingsAsync(
                    BinaryContent.Create(BinaryData.FromString(json)),
                    new RequestOptions { CancellationToken = ct });
                responseBody = result.GetRawResponse().Content;
            }
            catch (ClientResultException ex)
            {
                // Only the status code is kept: bodies may echo customer data.
                throw new EmbeddingProviderException(
                    ex.Status == 0 ? "Embedding router is unreachable." : $"Embedding router returned HTTP {ex.Status}.",
                    IsTransient(ex.Status), ex);
            }
            catch (HttpRequestException ex)
            {
                throw new EmbeddingProviderException("Embedding router is unreachable.", isTransient: true, ex);
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                throw new EmbeddingProviderException("Embedding router timed out.", isTransient: true, ex);
            }

            return Parse(responseBody);
        }, ct);

    internal IReadOnlyList<EmbeddingResult> Parse(BinaryData body)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException ex)
        {
            throw new EmbeddingProviderException("Embedding router returned malformed JSON.", isTransient: false, ex);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() == 0)
            {
                throw new EmbeddingProviderException("Embedding router returned no embeddings.", isTransient: false);
            }

            var results = new List<(int Index, float[] Vector)>();
            var position = 0;
            foreach (var item in data.EnumerateArray())
            {
                var index = item.TryGetProperty("index", out var idx) && idx.TryGetInt32(out var i) ? i : position;
                position++;

                if (!item.TryGetProperty("embedding", out var embedding))
                    throw new EmbeddingProviderException("Embedding item has no vector.", isTransient: false);

                results.Add((index, ReadVector(embedding)));
            }

            return results.OrderBy(r => r.Index)
                .Select(r => new EmbeddingResult(
                    Normalize(r.Vector), options.Model, options.ModelVersion, r.Vector.Length, r.Index))
                .ToList();
        }
    }

    private float[] ReadVector(JsonElement embedding)
    {
        if (embedding.ValueKind == JsonValueKind.Array)
        {
            var values = new List<float>(embedding.GetArrayLength());
            foreach (var v in embedding.EnumerateArray())
            {
                if (v.ValueKind != JsonValueKind.Number || !v.TryGetSingle(out var f))
                    throw new EmbeddingProviderException("Embedding contains a non-numeric value.", isTransient: false);
                values.Add(f);
            }

            return values.ToArray();
        }

        if (embedding.ValueKind == JsonValueKind.String)
        {
            // Some routers ignore encoding_format=float and return base64: float32 little-endian, or int8.
            byte[] raw;
            try { raw = Convert.FromBase64String(embedding.GetString()!); }
            catch (FormatException ex) { throw new EmbeddingProviderException("Embedding is not valid base64.", isTransient: false, ex); }

            // Decide by the configured dimensions, not by guessing: 1024 int8 bytes are also divisible by 4.
            if (raw.Length == options.Dimensions * sizeof(float)) return VectorCodec.ToFloats(raw);
            if (raw.Length == options.Dimensions) return raw.Select(b => (float)(sbyte)b).ToArray();
            throw new EmbeddingProviderException(
                $"Base64 embedding has {raw.Length} bytes, which matches neither float32 nor int8 for {options.Dimensions} dimensions.",
                isTransient: false);
        }

        throw new EmbeddingProviderException("Embedding has an unsupported format.", isTransient: false);
    }

    private static float[] Normalize(float[] vector)
    {
        try
        {
            return VectorMath.Normalize(vector);
        }
        catch (ArgumentException ex)
        {
            throw new EmbeddingProviderException("Embedding is empty, zero or not finite.", isTransient: false, ex);
        }
    }

    private static bool IsTransient(int status) => status is 0 or 408 or 409 or 425 or 429 || status >= 500;

    private static async Task<byte[]> ReadBoundedAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > maxBytes)
                throw new EmbeddingProviderException("Image exceeds the maximum allowed size.", isTransient: false);
            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }
}
