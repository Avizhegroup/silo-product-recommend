using System;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Silo.ProductRecommend.Persistence.Migrations;

/// <summary>
/// Issue #1, phases 4-7: stored recommendation requests (history + monitoring) and the evaluation dataset/runs.
/// The catalogue view <c>vw_ProductCatalog</c> is NOT created here: it belongs to the existing catalogue.
/// </summary>
[DbContext(typeof(ApplicationDbContext))]
[Migration("20261218000000_AddRecommendations")]
public partial class AddRecommendations : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "RecommendationRequests",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                PublicId = table.Column<Guid>(nullable: false),
                RequestedBy = table.Column<string>(maxLength: 256, nullable: false),
                QueryText = table.Column<string>(maxLength: 1000, nullable: true),
                HasImage = table.Column<bool>(nullable: false),
                Mode = table.Column<int>(nullable: false),
                RequirementsJson = table.Column<string>(nullable: true),
                ResultJson = table.Column<string>(nullable: false),
                ResultCount = table.Column<int>(nullable: false),
                UsedRerank = table.Column<bool>(nullable: false),
                Degraded = table.Column<bool>(nullable: false),
                EmbeddingMs = table.Column<int>(nullable: false),
                RetrievalMs = table.Column<int>(nullable: false),
                LlmMs = table.Column<int>(nullable: false),
                TotalMs = table.Column<int>(nullable: false),
                CreatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_RecommendationRequests", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "EvaluationCases",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                Name = table.Column<string>(maxLength: 200, nullable: false),
                QueryText = table.Column<string>(maxLength: 1000, nullable: false),
                FiltersJson = table.Column<string>(nullable: true),
                ExpectedProductIdsJson = table.Column<string>(nullable: false),
                IsActive = table.Column<bool>(nullable: false),
                CreatedBy = table.Column<string>(maxLength: 256, nullable: false),
                CreatedAt = table.Column<DateTime>(nullable: false)
            },
            constraints: table => { table.PrimaryKey("PK_EvaluationCases", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "EvaluationRuns",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                Strategy = table.Column<string>(maxLength: 50, nullable: false),
                ModelId = table.Column<string>(maxLength: 200, nullable: false),
                ModelVersion = table.Column<string>(maxLength: 100, nullable: false),
                K = table.Column<int>(nullable: false),
                CaseCount = table.Column<int>(nullable: false),
                Recall = table.Column<double>(nullable: false),
                Precision = table.Column<double>(nullable: false),
                Ndcg = table.Column<double>(nullable: false),
                ConstraintViolationRate = table.Column<double>(nullable: false),
                AverageLatencyMs = table.Column<double>(nullable: false),
                P95LatencyMs = table.Column<double>(nullable: false),
                StartedBy = table.Column<string>(maxLength: 256, nullable: false),
                StartedAt = table.Column<DateTime>(nullable: false),
                CompletedAt = table.Column<DateTime>(nullable: true)
            },
            constraints: table => { table.PrimaryKey("PK_EvaluationRuns", x => x.Id); });

        migrationBuilder.CreateTable(
            name: "EvaluationCaseResults",
            columns: table => new
            {
                Id = table.Column<long>(nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1")
                    .Annotation("Sqlite:Autoincrement", true),
                EvaluationRunId = table.Column<long>(nullable: false),
                EvaluationCaseId = table.Column<long>(nullable: false),
                ReturnedProductIdsJson = table.Column<string>(nullable: false),
                Recall = table.Column<double>(nullable: false),
                Precision = table.Column<double>(nullable: false),
                Ndcg = table.Column<double>(nullable: false),
                ConstraintViolations = table.Column<int>(nullable: false),
                LatencyMs = table.Column<int>(nullable: false),
                Error = table.Column<string>(maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EvaluationCaseResults", x => x.Id);
                table.ForeignKey("FK_EvaluationCaseResults_EvaluationRuns_EvaluationRunId", x => x.EvaluationRunId, "EvaluationRuns", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex("IX_RecommendationRequests_CreatedAt", "RecommendationRequests", "CreatedAt");
        migrationBuilder.CreateIndex("IX_RecommendationRequests_PublicId", "RecommendationRequests", "PublicId", unique: true);
        migrationBuilder.CreateIndex("IX_EvaluationRuns_StartedAt", "EvaluationRuns", "StartedAt");
        migrationBuilder.CreateIndex("IX_EvaluationCaseResults_EvaluationRunId", "EvaluationCaseResults", "EvaluationRunId");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable("EvaluationCaseResults");
        migrationBuilder.DropTable("EvaluationRuns");
        migrationBuilder.DropTable("EvaluationCases");
        migrationBuilder.DropTable("RecommendationRequests");
    }
}
