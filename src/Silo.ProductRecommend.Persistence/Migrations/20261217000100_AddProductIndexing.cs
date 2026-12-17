using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Silo.ProductRecommend.Persistence.Migrations;

/// <summary>Issue #1, phases 1 and 3: image metadata, embeddings, durable indexing jobs and the audit log.</summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261217000100_AddProductIndexing")]
public partial class AddProductIndexing : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ProductImages",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                PublicId = table.Column<Guid>(nullable: false),
                ProductId = table.Column<long>(nullable: false),
                RelativePath = table.Column<string>(maxLength: 500, nullable: false),
                FileName = table.Column<string>(maxLength: 260, nullable: false),
                ContentHash = table.Column<string>(maxLength: 64, nullable: false),
                Width = table.Column<int>(nullable: false),
                Height = table.Column<int>(nullable: false),
                MimeType = table.Column<string>(maxLength: 100, nullable: false),
                IsActive = table.Column<bool>(nullable: false),
                CreatedAt = table.Column<DateTime>(nullable: false),
                UpdatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_ProductImages", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "AuditLogs",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                UserName = table.Column<string>(maxLength: 256, nullable: false),
                Action = table.Column<string>(maxLength: 100, nullable: false),
                EntityType = table.Column<string>(maxLength: 100, nullable: false),
                EntityId = table.Column<string>(maxLength: 100, nullable: true),
                Details = table.Column<string>(maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_AuditLogs", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "IndexingJobs",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                ProductImageId = table.Column<long>(nullable: false),
                JobType = table.Column<int>(nullable: false),
                Status = table.Column<int>(nullable: false),
                AttemptCount = table.Column<int>(nullable: false),
                NextAttemptAt = table.Column<DateTime>(nullable: false),
                LeaseExpiresAt = table.Column<DateTime>(nullable: true),
                LastError = table.Column<string>(maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTime>(nullable: false),
                UpdatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IndexingJobs", x => x.Id);
                table.ForeignKey("FK_IndexingJobs_ProductImages_ProductImageId", x => x.ProductImageId, "ProductImages", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ProductImageEmbeddings",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                ProductImageId = table.Column<long>(nullable: false),
                ProductId = table.Column<long>(nullable: false),
                ModelId = table.Column<string>(maxLength: 200, nullable: false),
                ModelVersion = table.Column<string>(maxLength: 100, nullable: false),
                Dimensions = table.Column<int>(nullable: false),
                ChunkIndex = table.Column<int>(nullable: false),
                Vector = table.Column<byte[]>(nullable: false),
                Normalization = table.Column<string>(maxLength: 50, nullable: false),
                PreprocessingConfig = table.Column<string>(maxLength: 1000, nullable: true),
                SourceContentHash = table.Column<string>(maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ProductImageEmbeddings", x => x.Id);
                table.ForeignKey("FK_ProductImageEmbeddings_ProductImages_ProductImageId", x => x.ProductImageId, "ProductImages", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_AuditLogs_CreatedAt", "AuditLogs", "CreatedAt");
        migrationBuilder.CreateIndex("IX_IndexingJobs_ProductImageId", "IndexingJobs", "ProductImageId");
        migrationBuilder.CreateIndex("IX_IndexingJobs_Status_NextAttemptAt", "IndexingJobs", new[] { "Status", "NextAttemptAt" });
        migrationBuilder.CreateIndex("IX_ProductImageEmbeddings_ProductId_ModelId_ModelVersion", "ProductImageEmbeddings", new[] { "ProductId", "ModelId", "ModelVersion" });
        migrationBuilder.CreateIndex("IX_ProductImageEmbeddings_ProductImageId_ModelId_ModelVersion_ChunkIndex", "ProductImageEmbeddings", new[] { "ProductImageId", "ModelId", "ModelVersion", "ChunkIndex" }, unique: true);
        migrationBuilder.CreateIndex("IX_ProductImages_ProductId", "ProductImages", "ProductId");
        migrationBuilder.CreateIndex("IX_ProductImages_ProductId_RelativePath", "ProductImages", new[] { "ProductId", "RelativePath" }, unique: true);
        migrationBuilder.CreateIndex("IX_ProductImages_PublicId", "ProductImages", "PublicId", unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("AuditLogs");
        migrationBuilder.DropTable("IndexingJobs");
        migrationBuilder.DropTable("ProductImageEmbeddings");
        migrationBuilder.DropTable("ProductImages");
    }
}
