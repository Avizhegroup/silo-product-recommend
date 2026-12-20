using Silo.ProductRecommend.Application.Dtos;
using System.Runtime.CompilerServices;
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

/// <summary>Stand-in for the embedding model: no network, fully scriptable.</summary>
public sealed class FakeEmbeddingService : IMultimodalEmbeddingService
{
    public Func<IReadOnlyList<EmbeddingResult>> OnImage { get; set; } = () => [];
    public Func<string, EmbeddingResult> OnText { get; set; } = _ => throw new NotSupportedException();
    public Exception? ExceptionToThrow { get; set; }
    public int ImageCalls { get; private set; }
    public int TextCalls { get; private set; }

    public Task<IReadOnlyList<EmbeddingResult>> EmbedImageAsync(Stream image, string contentType, CancellationToken cancellationToken)
    {
        ImageCalls++;
        if (ExceptionToThrow is not null) throw ExceptionToThrow;
        return Task.FromResult(OnImage());
    }

    public Task<EmbeddingResult> EmbedTextQueryAsync(string text, CancellationToken cancellationToken)
    {
        TextCalls++;
        if (ExceptionToThrow is not null) throw ExceptionToThrow;
        return Task.FromResult(OnText(text));
    }
}

public sealed class FakeRequirementsExtractor : IRequirementsExtractor
{
    public SearchRequirements Result { get; set; } = SearchRequirements.Empty;
    public bool Throw { get; set; }
    public int Calls { get; private set; }
    public RequirementsRequest? LastRequest { get; private set; }

    public Task<SearchRequirements> ExtractAsync(RequirementsRequest request, CancellationToken ct)
    {
        Calls++;
        LastRequest = request;
        return Throw ? throw new InvalidOperationException("llm down") : Task.FromResult(Result);
    }
}

public sealed class FakeReranker : ICandidateReranker
{
    public long[] OrderIds { get; set; } = [];
    public bool Throw { get; set; }
    public int Calls { get; private set; }
    public RerankRequest? LastRequest { get; private set; }

    public Task<RerankResult> RerankAsync(RerankRequest request, CancellationToken ct)
    {
        Calls++;
        LastRequest = request;
        if (Throw) throw new InvalidOperationException("llm down");
        return Task.FromResult(new RerankResult(
            OrderIds.Select(id => new RerankedItem(id, $"why {id}", ["match"], ["colour"])).ToList()));
    }
}

/// <summary>Scripted image-folder scan: no file system involved.</summary>
public sealed class FakeImageScanner : IProductImageScanner
{
    public List<ScanEntry> Entries { get; } = [];
    public Exception? Throw { get; set; }

    public async IAsyncEnumerable<ScanEntry> ScanAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (Throw is not null) throw Throw;
        foreach (var entry in Entries.ToList())
        {
            await Task.Yield();
            yield return entry;
        }
    }
}
