using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Configurations;

public sealed class CatalogProductConfiguration : IEntityTypeConfiguration<CatalogProduct>
{
    public const string ViewName = "vw_ProductCatalog";

    public void Configure(EntityTypeBuilder<CatalogProduct> b)
    {
        // Keyless + view: never created or altered by migrations. The DBA owns the view.
        b.HasNoKey();
        b.ToView(ViewName);
        b.Property(x => x.Price).HasPrecision(18, 2);
    }
}

public sealed class RecommendationRequestConfiguration : IEntityTypeConfiguration<RecommendationRequest>
{
    public void Configure(EntityTypeBuilder<RecommendationRequest> b)
    {
        b.ToTable("RecommendationRequests");
        b.HasKey(x => x.Id);
        b.Property(x => x.RequestedBy).IsRequired().HasMaxLength(256);
        b.Property(x => x.QueryText).HasMaxLength(RecommendationRequest.MaxQueryLength);
        b.Property(x => x.Mode).HasConversion<int>();
        b.Property(x => x.ResultJson).IsRequired();
        b.HasIndex(x => x.PublicId).IsUnique();
        b.HasIndex(x => x.CreatedAt);
    }
}

public sealed class EvaluationCaseConfiguration : IEntityTypeConfiguration<EvaluationCase>
{
    public void Configure(EntityTypeBuilder<EvaluationCase> b)
    {
        b.ToTable("EvaluationCases");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).IsRequired().HasMaxLength(200);
        b.Property(x => x.QueryText).IsRequired().HasMaxLength(RecommendationRequest.MaxQueryLength);
        b.Property(x => x.ExpectedProductIdsJson).IsRequired();
        b.Property(x => x.CreatedBy).IsRequired().HasMaxLength(256);
    }
}

public sealed class EvaluationRunConfiguration : IEntityTypeConfiguration<EvaluationRun>
{
    public void Configure(EntityTypeBuilder<EvaluationRun> b)
    {
        b.ToTable("EvaluationRuns");
        b.HasKey(x => x.Id);
        b.Property(x => x.Strategy).IsRequired().HasMaxLength(50);
        b.Property(x => x.ModelId).IsRequired().HasMaxLength(200);
        b.Property(x => x.ModelVersion).IsRequired().HasMaxLength(100);
        b.Property(x => x.StartedBy).IsRequired().HasMaxLength(256);
        b.HasIndex(x => x.StartedAt);
    }
}

public sealed class EvaluationCaseResultConfiguration : IEntityTypeConfiguration<EvaluationCaseResult>
{
    public void Configure(EntityTypeBuilder<EvaluationCaseResult> b)
    {
        b.ToTable("EvaluationCaseResults");
        b.HasKey(x => x.Id);
        b.Property(x => x.ReturnedProductIdsJson).IsRequired();
        b.Property(x => x.Error).HasMaxLength(200);
        b.HasOne(x => x.EvaluationRun).WithMany().HasForeignKey(x => x.EvaluationRunId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.EvaluationRunId);
    }
}
