using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Persistence;

namespace Silo.ProductRecommend.Tests.Support;

/// <summary>
/// Real EF Core on in-memory SQLite (so SQL, indexes and transactions are exercised) with fakes for everything
/// outside the process: clock, image storage and the embedding provider.
/// </summary>
public abstract class TestBase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    protected FakeClock Clock { get; } = new(new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc));
    protected FakeImageStorage Storage { get; } = new();
    protected FakeEmbeddingService Embeddings { get; } = new();

    protected IndexingSettings Settings { get; } = new()
    {
        ModelId = "test-model",
        ModelVersion = "v1",
        ExpectedDimensions = 4,
        MaxAttempts = 3,
        LeaseDuration = TimeSpan.FromMinutes(5),
        BaseRetryDelay = TimeSpan.FromSeconds(30),
        MaxRetryDelay = TimeSpan.FromMinutes(10)
    };

    protected TestBase()
    {
        // Two chunks by default, matching Settings (4 dimensions).
        Embeddings.OnImage = () => [Vec(1f, 0), Vec(2f, 1)];

        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton(Settings);
        services.AddSingleton<IImageStorage>(Storage);
        services.AddSingleton<IMultimodalEmbeddingService>(Embeddings);
        services.AddPersistence(o => o.UseSqlite(_connection));
        services.AddApplication();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        Db.Database.EnsureCreated();
    }

    protected IServiceProvider Services => _scope.ServiceProvider;
    protected ApplicationDbContext Db => Services.GetRequiredService<ApplicationDbContext>();
    protected IDispatcher Dispatcher => Services.GetRequiredService<IDispatcher>();

    protected static string Hash(char c) => new(c, 64);

    protected static EmbeddingResult Vec(float value, int? chunk, string model = "test-model", string version = "v1", int dims = 4) =>
        new(Enumerable.Repeat(value, dims).ToArray(), model, version, dims, chunk);

    protected Task<RegisterImageResult> RegisterAsync(long productId = 1001, string path = "1001/a.jpg", string? hash = null) =>
        Dispatcher.SendAsync(new RegisterProductImageCommand(
            productId, path, Path.GetFileName(path), "image/jpeg", 800, 600, hash ?? Hash('a')));

    protected void PutFile(string path) => Storage.Files[path] = [1, 2, 3];

    protected Task<ProcessJobResult> ProcessAsync() => Dispatcher.SendAsync(new ProcessNextIndexingJobCommand());

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }
}
