using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Persistence.Repositories;

namespace Silo.ProductRecommend.Persistence;

public static class PersistenceRegistration
{
    /// <summary>Provider comes from configuration: "SqlServer" (production) or "Sqlite" (development/tests).</summary>
    public static IServiceCollection AddPersistence(this IServiceCollection services, string provider, string connectionString) =>
        services.AddPersistence(options =>
        {
            switch (provider.Trim().ToLowerInvariant())
            {
                case "sqlserver":
                    options.UseSqlServer(connectionString);
                    break;
                case "sqlite":
                    options.UseSqlite(connectionString);
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported Database:Provider '{provider}'. Use SqlServer or Sqlite.");
            }
        });

    public static IServiceCollection AddPersistence(this IServiceCollection services, Action<DbContextOptionsBuilder> configure)
    {
        services.AddDbContext<ApplicationDbContext>(configure);
        services.AddScoped<IProductImageRepository, ProductImageRepository>();
        services.AddScoped<IIndexingJobRepository, IndexingJobRepository>();
        services.AddScoped<IProductImageEmbeddingRepository, ProductImageEmbeddingRepository>();
        services.AddScoped<IVectorSearchRepository, VectorSearchRepository>();
        services.AddScoped<ICatalogRepository, CatalogRepository>();
        services.AddScoped<IRecommendationRepository, RecommendationRepository>();
        services.AddScoped<IEvaluationRepository, EvaluationRepository>();
        services.AddScoped<ITransactionRunner, EfTransactionRunner>();
        services.AddScoped<IAuditService, EfAuditService>();
        return services;
    }
}
