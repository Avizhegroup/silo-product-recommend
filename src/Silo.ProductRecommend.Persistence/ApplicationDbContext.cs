using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence;

/// <summary>One context for Identity and the domain tables.</summary>
public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : IdentityDbContext<ApplicationUser>(options)
{
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<ProductImageEmbedding> ProductImageEmbeddings => Set<ProductImageEmbedding>();
    public DbSet<IndexingJob> IndexingJobs => Set<IndexingJob>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RecommendationRequest> RecommendationRequests => Set<RecommendationRequest>();
    public DbSet<EvaluationCase> EvaluationCases => Set<EvaluationCase>();
    public DbSet<EvaluationRun> EvaluationRuns => Set<EvaluationRun>();
    public DbSet<EvaluationCaseResult> EvaluationCaseResults => Set<EvaluationCaseResult>();

    /// <summary>Read-only view over the existing catalogue (see Docs/sql/vw_ProductCatalog.sql).</summary>
    public DbSet<CatalogProduct> CatalogProducts => Set<CatalogProduct>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Migrations are hand-maintained (see README), so the pending-model-changes check is suppressed.
        optionsBuilder.ConfigureWarnings(w => w.Ignore(RelationalEventId.PendingModelChangesWarning));
    }
}
