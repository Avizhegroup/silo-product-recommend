using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Configurations;

public sealed class ProductImageConfiguration : IEntityTypeConfiguration<ProductImage>
{
    public void Configure(EntityTypeBuilder<ProductImage> b)
    {
        b.ToTable("ProductImages");
        b.HasKey(x => x.Id);
        b.Property(x => x.RelativePath).IsRequired().HasMaxLength(500);
        b.Property(x => x.FileName).IsRequired().HasMaxLength(260);
        b.Property(x => x.ContentHash).IsRequired().HasMaxLength(64);
        b.Property(x => x.MimeType).IsRequired().HasMaxLength(100);

        // Business uniqueness is enforced in the database too.
        b.HasIndex(x => new { x.ProductId, x.RelativePath }).IsUnique();
        b.HasIndex(x => x.PublicId).IsUnique();
        b.HasIndex(x => x.ProductId);
    }
}
