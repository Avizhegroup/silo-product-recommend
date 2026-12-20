using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Features.Recommendations;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Persistence;

namespace Silo.ProductRecommend.Tests.Support;

/// <summary>
/// Real EF Core on in-memory SQLite (so SQL, indexes and transactions are exercised) with fakes for everything
/// outside the process: clock, image storage, embedding model and the two LLM steps.
/// </summary>
public abstract class TestBase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    protected FakeClock Clock { get; } = new(new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc));
    protected FakeImageStorage Storage { get; } = new();
    protected FakeEmbeddingService Embeddings { get; } = new();
    protected FakeRequirementsExtractor Extractor { get; } = new();
    protected FakeReranker Reranker { get; } = new();
    protected FakeImageScanner Scanner { get; } = new();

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

    protected RecommendationSettings RecSettings { get; } = new() { RerankShortlistSize = 3 };

    protected TestBase()
    {
        // Two chunks by default, matching Settings (4 dimensions). Text queries point along the first axis.
        Embeddings.OnImage = () => [Vec(1f, 0), Vec(2f, 1)];
        Embeddings.OnText = _ => Dir(0, 2f, 0, 0, 0);

        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<TimeProvider>(Clock);
        services.AddSingleton(Settings);
        services.AddSingleton(RecSettings);
        services.AddSingleton<IImageStorage>(Storage);
        services.AddSingleton<IMultimodalEmbeddingService>(Embeddings);
        services.AddSingleton<IRequirementsExtractor>(Extractor);
        services.AddSingleton<ICandidateReranker>(Reranker);
        services.AddSingleton<IProductImageScanner>(Scanner);
        services.AddPersistence(o => o.UseSqlite(_connection));
        services.AddApplication();

        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        Db.Database.EnsureCreated();

        // The catalogue view belongs to the existing database; in tests it is a plain table with the same columns.
        Db.Database.ExecuteSqlRaw("""
            CREATE TABLE vw_ProductCatalog (
                ProductId INTEGER NOT NULL, Title TEXT NOT NULL, Brand TEXT NULL, Category TEXT NULL, Description TEXT NULL,
                Price TEXT NULL, Currency TEXT NULL, InStock INTEGER NOT NULL, IsActive INTEGER NOT NULL, AttributesJson TEXT NULL)
            """);
    }

    protected IServiceProvider Services => _scope.ServiceProvider;
    protected ApplicationDbContext Db => Services.GetRequiredService<ApplicationDbContext>();
    protected IDispatcher Dispatcher => Services.GetRequiredService<IDispatcher>();

    protected static string Hash(char c) => new(c, 64);

    /// <summary>A vector of <paramref name="dims"/> equal values (enough for indexing tests).</summary>
    protected static EmbeddingResult Vec(float value, int? chunk, string model = "test-model", string version = "v1", int dims = 4) =>
        new(Enumerable.Repeat(value, dims).ToArray(), model, version, dims, chunk);

    /// <summary>An explicit (not normalised) vector, for ranking tests.</summary>
    protected static EmbeddingResult Dir(int chunk, params float[] values) =>
        new(values, "test-model", "v1", values.Length, chunk);

    protected Task<RegisterImageResult> RegisterAsync(long productId = 1001, string path = "1001/a.jpg", string? hash = null) =>
        Dispatcher.SendAsync(new RegisterProductImageCommand(
            productId, path, Path.GetFileName(path), "image/jpeg", 800, 600, hash ?? Hash('a')));

    protected void PutFile(string path) => Storage.Files[path] = [1, 2, 3];

    protected Task<ProcessJobResult> ProcessAsync() => Dispatcher.SendAsync(new ProcessNextIndexingJobCommand());

    /// <summary>
    /// Seeds one product completely: catalogue row, an image and its stored (L2-normalised) vector, bypassing the
    /// worker so ranking tests can control similarity exactly.
    /// </summary>
    protected async Task<ProductImage> SeedProductAsync(
        long productId, float[] vector, string? brand = "Good", decimal? price = 1000, bool inStock = true, bool active = true,
        string currency = "IRR", string? attributesJson = null, string? modelVersion = null, bool imageActive = true, string? title = null)
    {
        var now = Clock.UtcNow;
        var image = new ProductImage
        {
            ProductId = productId, RelativePath = $"{productId}/main.jpg", FileName = "main.jpg", ContentHash = Hash('a'),
            MimeType = "image/jpeg", Width = 100, Height = 100, IsActive = imageActive, CreatedAt = now, UpdatedAt = now
        };
        Db.ProductImages.Add(image);
        await Db.SaveChangesAsync();

        Db.ProductImageEmbeddings.Add(new ProductImageEmbedding
        {
            ProductImageId = image.Id, ProductId = productId, ModelId = Settings.ModelId, ModelVersion = modelVersion ?? Settings.ModelVersion,
            Dimensions = vector.Length, ChunkIndex = 0, Vector = VectorCodec.ToBytes(VectorMath.Normalize(vector)),
            Normalization = "L2", SourceContentHash = image.ContentHash, CreatedAt = now
        });
        await Db.SaveChangesAsync();

        await AddCatalogRowAsync(productId, title ?? $"P{productId}", brand, price, inStock, active, currency, attributesJson);
        PutFile(image.RelativePath);
        return image;
    }

    protected Task AddCatalogRowAsync(
        long productId, string title, string? brand = "Good", decimal? price = 1000, bool inStock = true, bool active = true,
        string? currency = "IRR", string? attributesJson = null) =>
        Db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO vw_ProductCatalog (ProductId, Title, Brand, Category, Description, Price, Currency, InStock, IsActive, AttributesJson)
            VALUES ({productId}, {title}, {brand}, {"shoes"}, {null as string}, {price}, {currency}, {inStock}, {active}, {attributesJson})
            """);

    protected Task<RecommendationResultDto> RecommendAsync(
        string? text = "q", RecommendationFilters? filters = null, byte[]? image = null, int page = 1, int pageSize = 10, string user = "alice") =>
        Dispatcher.SendAsync(new RecommendProductsCommand(text, image, filters ?? RecommendationFilters.None, page, pageSize, user));

    /// <summary>Minimal valid JPEG header; the app only sniffs the magic bytes.</summary>
    protected static byte[] JpegBytes() => [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, 0x4A, 0x46];

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        _connection.Dispose();
        GC.SuppressFinalize(this);
    }
}
