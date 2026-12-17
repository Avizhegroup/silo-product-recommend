using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Configurations;

public sealed class ProductImageEmbeddingConfiguration : IEntityTypeConfiguration<ProductImageEmbedding>
{
    public void Configure(EntityTypeBuilder<ProductImageEmbedding> b)
    {
        b.ToTable("ProductImageEmbeddings");
        b.HasKey(x => x.Id);
        b.Property(x => x.ModelId).IsRequired().HasMaxLength(200);
        b.Property(x => x.ModelVersion).IsRequired().HasMaxLength(100);
        b.Property(x => x.Normalization).IsRequired().HasMaxLength(50);
        b.Property(x => x.PreprocessingConfig).HasMaxLength(1000);
        b.Property(x => x.SourceContentHash).IsRequired().HasMaxLength(64);
        b.Property(x => x.Vector).IsRequired(); // varbinary(max); can move to SQL Server VECTOR behind the repository later

        b.HasOne(x => x.ProductImage)
            .WithMany()
            .HasForeignKey(x => x.ProductImageId)
            .OnDelete(DeleteBehavior.Cascade);

        // No duplicate active vectors for the same image/model/version/chunk.
        b.HasIndex(x => new { x.ProductImageId, x.ModelId, x.ModelVersion, x.ChunkIndex }).IsUnique();
        b.HasIndex(x => new { x.ProductId, x.ModelId, x.ModelVersion });
    }
}
