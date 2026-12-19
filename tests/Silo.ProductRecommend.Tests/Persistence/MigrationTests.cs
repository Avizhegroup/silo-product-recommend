using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Silo.ProductRecommend.Persistence;

namespace Silo.ProductRecommend.Tests.Persistence;

/// <summary>
/// Migrations are hand-written, so these tests are the safety net: they must apply cleanly and must produce the
/// same tables and columns as the EF model.
/// </summary>
public class MigrationTests
{
    private static ApplicationDbContext NewContext(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<ApplicationDbContext>().UseSqlite(connection).Options);

    private static SqliteConnection OpenMemory()
    {
        var connection = new SqliteConnection("DataSource=:memory:");
        connection.Open();
        return connection;
    }

    private static Dictionary<string, SortedSet<string>> ReadSchema(SqliteConnection connection)
    {
        var schema = new Dictionary<string, SortedSet<string>>();

        using var tables = connection.CreateCommand();
        tables.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name <> '__EFMigrationsHistory'";
        var names = new List<string>();
        using (var reader = tables.ExecuteReader())
        {
            while (reader.Read()) names.Add(reader.GetString(0));
        }

        foreach (var table in names)
        {
            using var columns = connection.CreateCommand();
            columns.CommandText = $"PRAGMA table_info('{table}')";
            var set = new SortedSet<string>(StringComparer.Ordinal);
            using var reader = columns.ExecuteReader();
            while (reader.Read()) set.Add(reader.GetString(1));
            schema[table] = set;
        }

        return schema;
    }

    private static Dictionary<string, SortedSet<string>> ReadIndexes(SqliteConnection connection, params string[] tables)
    {
        var result = new Dictionary<string, SortedSet<string>>();
        foreach (var table in tables)
        {
            using var command = connection.CreateCommand();
            command.CommandText = $"PRAGMA index_list('{table}')";
            var set = new SortedSet<string>(StringComparer.Ordinal);
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.GetString(1);
                if (!name.StartsWith("sqlite_autoindex", StringComparison.Ordinal)) set.Add(name + (reader.GetInt32(2) == 1 ? " (unique)" : ""));
            }

            result[table] = set;
        }

        return result;
    }

    [Fact]
    public async Task Migrations_AreDiscovered_InOrder()
    {
        using var connection = OpenMemory();
        await using var db = NewContext(connection);

        Assert.Equal(
            new[]
            {
                "20261217000000_InitialIdentity",
                "20261217000100_AddProductIndexing",
                "20261218000000_AddRecommendations"
            },
            db.Database.GetMigrations());
    }

    [Fact]
    public async Task Migrate_OnEmptyDatabase_AppliesEverything()
    {
        using var connection = OpenMemory();
        await using var db = NewContext(connection);

        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(3, (await db.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task MigratedSchema_MatchesTheEfModel()
    {
        using var migrated = OpenMemory();
        using var created = OpenMemory();
        await using (var db = NewContext(migrated)) await db.Database.MigrateAsync();
        await using (var db = NewContext(created)) await db.Database.EnsureCreatedAsync();

        var fromMigrations = ReadSchema(migrated);
        var fromModel = ReadSchema(created);

        // AspNetUserPasskeys exists only in newer Identity schema versions and is not used by this app.
        foreach (var (table, columns) in fromModel.Where(t => t.Key != "AspNetUserPasskeys"))
        {
            Assert.True(fromMigrations.ContainsKey(table), $"Migrations do not create table {table}.");
            Assert.True(columns.SetEquals(fromMigrations[table]),
                $"Column mismatch in {table}: model=[{string.Join(",", columns)}] migrations=[{string.Join(",", fromMigrations[table])}]");
        }
    }

    [Fact]
    public async Task MigratedIndexes_MatchTheEfModel_ForDomainTables()
    {
        using var migrated = OpenMemory();
        using var created = OpenMemory();
        await using (var db = NewContext(migrated)) await db.Database.MigrateAsync();
        await using (var db = NewContext(created)) await db.Database.EnsureCreatedAsync();

        var tables = new[]
        {
            "ProductImages", "ProductImageEmbeddings", "IndexingJobs", "AuditLogs",
            "RecommendationRequests", "EvaluationCases", "EvaluationRuns", "EvaluationCaseResults"
        };
        var fromMigrations = ReadIndexes(migrated, tables);
        var fromModel = ReadIndexes(created, tables);

        foreach (var table in tables)
        {
            Assert.True(fromModel[table].SetEquals(fromMigrations[table]),
                $"Index mismatch in {table}: model=[{string.Join(", ", fromModel[table])}] migrations=[{string.Join(", ", fromMigrations[table])}]");
        }
    }

    [Fact]
    public async Task Down_RemovesTheIndexingTables_AndKeepsIdentity()
    {
        using var connection = OpenMemory();
        await using var db = NewContext(connection);
        await db.Database.MigrateAsync();

        await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("20261217000000_InitialIdentity");

        var schema = ReadSchema(connection);
        Assert.DoesNotContain("ProductImages", schema.Keys);
        Assert.Contains("AspNetUsers", schema.Keys);
    }

    [Fact]
    public async Task Down_FromLatest_RemovesOnlyTheRecommendationTables()
    {
        using var connection = OpenMemory();
        await using var db = NewContext(connection);
        await db.Database.MigrateAsync();

        await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("20261217000100_AddProductIndexing");

        var schema = ReadSchema(connection);
        Assert.DoesNotContain("RecommendationRequests", schema.Keys);
        Assert.DoesNotContain("EvaluationRuns", schema.Keys);
        Assert.Contains("ProductImages", schema.Keys);
    }

    [Fact]
    public async Task MigrationsDoNotCreateTheCatalogueView()
    {
        using var connection = OpenMemory();
        await using var db = NewContext(connection);
        await db.Database.MigrateAsync();

        Assert.DoesNotContain("vw_ProductCatalog", ReadSchema(connection).Keys); // owned by the existing catalogue
    }
}
