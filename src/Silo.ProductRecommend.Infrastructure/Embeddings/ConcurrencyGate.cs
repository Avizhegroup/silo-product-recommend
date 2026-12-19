namespace Silo.ProductRecommend.Infrastructure.Embeddings;

/// <summary>Bounds simultaneous calls to a paid external service so a traffic spike cannot exhaust its rate limit.</summary>
public abstract class ConcurrencyGate(int maxConcurrency) : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(Math.Max(1, maxConcurrency));

    public async Task<T> RunAsync<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _semaphore.WaitAsync(ct);
        try
        {
            return await work();
        }
        finally
        {
            _semaphore.Release();
        }
    }

    public void Dispose() => _semaphore.Dispose();
}

public sealed class EmbeddingGate(int maxConcurrency) : ConcurrencyGate(maxConcurrency);

public sealed class LlmGate(int maxConcurrency) : ConcurrencyGate(maxConcurrency);
