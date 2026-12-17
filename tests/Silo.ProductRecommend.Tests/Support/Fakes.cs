using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Tests.Support;

/// <summary>Controllable clock so backoff/lease behaviour is deterministic.</summary>
public sealed class FakeClock(DateTime startUtc) : TimeProvider
{
    private DateTimeOffset _now = new(DateTime.SpecifyKind(startUtc, DateTimeKind.Utc));

    public DateTime UtcNow => _now.UtcDateTime;
    public void Advance(TimeSpan by) => _now += by;
    public override DateTimeOffset GetUtcNow() => _now;
}

/// <summary>In-memory stand-in for the image folder.</summary>
public sealed class FakeImageStorage : IImageStorage
{
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);

    public Task<Stream> OpenReadAsync(string relativePath, CancellationToken ct) =>
        Files.TryGetValue(relativePath, out var bytes)
            ? Task.FromResult<Stream>(new MemoryStream(bytes))
            : throw new FileNotFoundException("missing", relativePath);
}

/// <summary>Stand-in for the external embedding provider: no network, fully scriptable.</summary>
public sealed class FakeEmbeddingService : IMultimodalEmbeddingService
{
    public Func<IReadOnlyList<EmbeddingResult>> OnImage { get; set; } = () => [];
    public Exception? ExceptionToThrow { get; set; }
    public int ImageCalls { get; private set; }

    public Task<IReadOnlyList<EmbeddingResult>> EmbedImageAsync(Stream image, string contentType, CancellationToken cancellationToken)
    {
        ImageCalls++;
        if (ExceptionToThrow is not null)
        {
            throw ExceptionToThrow;
        }

        return Task.FromResult(OnImage());
    }

    public Task<EmbeddingResult> EmbedTextQueryAsync(string text, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
