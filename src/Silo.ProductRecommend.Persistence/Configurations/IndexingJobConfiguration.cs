using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Silo.ProductRecommend.Domain.Entities;

namespace Silo.ProductRecommend.Persistence.Configurations;

public sealed class IndexingJobConfiguration : IEntityTypeConfiguration<IndexingJob>
{
    public void Configure(EntityTypeBuilder<IndexingJob> b)
    {
        b.ToTable("IndexingJobs");
        b.HasKey(x => x.Id);
        b.Property(x => x.LastError).HasMaxLength(IndexingJob.MaxErrorLength);
        b.Property(x => x.JobType).HasConversion<int>();
        b.Property(x => x.Status).HasConversion<int>();

        b.HasOne(x => x.ProductImage)
            .WithMany()
            .HasForeignKey(x => x.ProductImageId)
            .OnDelete(DeleteBehavior.Cascade);

        b.HasIndex(x => new { x.Status, x.NextAttemptAt }); // claim query
        b.HasIndex(x => x.ProductImageId);
    }
}
