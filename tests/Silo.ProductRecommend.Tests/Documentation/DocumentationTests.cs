using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Infrastructure.Options;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Tests.Documentation;

/// <summary>Locates the repository and reads files from it. Documentation tests read the real files, not copies.</summary>
internal static class Repo
{
    public static string Root { get; } = FindRoot();

    private static string FindRoot()
    {
        // Optional override for running the tests from a copy outside the repository.
        var overridden = Environment.GetEnvironmentVariable("SILO_REPO_ROOT");
        if (!string.IsNullOrEmpty(overridden)) return overridden;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Silo.ProductRecommend.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Repository root (Silo.ProductRecommend.slnx) not found.");
    }

    public static string Path_(string relative) => Path.Combine(Root, relative.Replace('/', Path.DirectorySeparatorChar));
    public static string Read(string relative) => File.ReadAllText(Path_(relative)).Replace("\r\n", "\n");

    public static IEnumerable<string> Files(string relativeDir, string pattern) =>
        Directory.EnumerateFiles(Path_(relativeDir), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>appsettings.json files contain comments, which the .NET configuration system allows.</summary>
    public static JsonDocument Json(string relative) =>
        JsonDocument.Parse(File.ReadAllText(Path_(relative)), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

    public const string WebSettings = "src/Silo.ProductRecommend.Web/appsettings.json";
    public const string WorkerSettings = "src/Silo.ProductRecommend.Worker/appsettings.json";

    public static IEnumerable<string> PropertyNames(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) yield break;
        foreach (var property in element.EnumerateObject())
        {
            yield return property.Name;
            foreach (var child in PropertyNames(property.Value)) yield return child;
        }
    }
}

public class DocumentationTests
{
    private static readonly string[] Documents =
        ["README.md", "AGENTS.md", "DESIGN.md", "TESTING.md", "Docs/architecture-doc.md"];

    [Theory]
    [InlineData("README.md")]
    [InlineData("AGENTS.md")]
    [InlineData("DESIGN.md")]
    [InlineData("TESTING.md")]
    [InlineData("Docs/architecture-doc.md")]
    [InlineData("Docs/sql/vw_ProductCatalog.sql")]
    public void RequiredDocuments_Exist_AndAreSubstantial(string relative) =>
        Assert.True(File.Exists(Repo.Path_(relative)) && Repo.Read(relative).Length > 500, $"{relative} is missing or nearly empty.");

    [Fact]
    public void Readme_DocumentsEverySettingOfBothAppSettingsFiles()
    {
        var readme = Repo.Read("README.md");
        var names = new HashSet<string>();
        foreach (var file in new[] { Repo.WebSettings, Repo.WorkerSettings })
        {
            using var doc = Repo.Json(file);
            names.UnionWith(Repo.PropertyNames(doc.RootElement));
        }

        Assert.NotEmpty(names);
        foreach (var name in names)
        {
            Assert.True(readme.Contains($"\"{name}\""), $"README.md does not mention the appsettings.json setting \"{name}\".");
        }
    }

    [Fact]
    public void Readme_MentionsEveryPageRoute()
    {
        var readme = Repo.Read("README.md");
        var routes = Repo.Files("src/Silo.ProductRecommend.Web/Components", "*.razor")
            .Select(f => Regex.Match(File.ReadAllText(f), "^@page\\s+\"([^\"]+)\"", RegexOptions.Multiline))
            .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();

        Assert.NotEmpty(routes);
        foreach (var route in routes) Assert.True(readme.Contains($"`{route}`"), $"README.md does not document the page {route}.");
    }

    [Fact]
    public void Readme_MentionsEveryApiRoute_AndTheSidebarLabels()
    {
        var readme = Repo.Read("README.md");

        var sources = Repo.Files("src/Silo.ProductRecommend.Web/Endpoints", "*.cs").Append(Repo.Path_("src/Silo.ProductRecommend.Web/Program.cs"));
        var routes = sources
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "Map(?:Get|Post|HealthChecks)\\(\\s*\"(/[^\"]+)\"").Select(m => m.Groups[1].Value))
            .Select(r => Regex.Replace(r, ":[a-z]+(?=\\})", ""))   // {productId:long} -> {productId}
            .Distinct().ToList();

        Assert.True(routes.Count >= 7, "Expected the API, account and health routes to be found.");
        foreach (var route in routes) Assert.True(readme.Contains(route), $"README.md does not document the route {route}.");

        var labels = Regex.Matches(File.ReadAllText(Repo.Path_("src/Silo.ProductRecommend.Web/Navigation/NavigationItems.cs")), "Text = \"([^\"]+)\"")
            .Select(m => m.Groups[1].Value).ToList();
        Assert.NotEmpty(labels);
        foreach (var label in labels) Assert.True(readme.Contains(label), $"README.md does not mention the menu item «{label}».");
    }

    [Fact]
    public void TestingGuide_ListsEveryTestFile()
    {
        var testing = Repo.Read("TESTING.md");
        var root = Repo.Path_("tests/Silo.ProductRecommend.Tests");

        var files = Repo.Files("tests/Silo.ProductRecommend.Tests", "*.cs")
            .Select(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'))
            .ToList();

        Assert.True(files.Count > 20);
        foreach (var file in files) Assert.True(testing.Contains($"`{file}`"), $"TESTING.md does not list {file}.");
    }

    [Fact]
    public void AgentsGuide_MentionsEveryProjectOfTheSolution()
    {
        var agents = Repo.Read("AGENTS.md");
        var projects = Regex.Matches(Repo.Read("Silo.ProductRecommend.slnx"), "Path=\"[^\"]*/([^/\"]+)\\.csproj\"").Select(m => m.Groups[1].Value).ToList();

        Assert.True(projects.Count >= 7);
        foreach (var project in projects) Assert.True(agents.Contains(project), $"AGENTS.md does not mention the project {project}.");
    }

    [Fact]
    public void ArchitectureDoc_ReflectsTheCurrentStack_Tables_AndHandlers()
    {
        var doc = Repo.Read("Docs/architecture-doc.md");

        Assert.Contains("Telerik", doc);
        Assert.Contains("OpenAI", doc);
        Assert.Contains("Microsoft Agent Framework", doc);
        Assert.DoesNotContain("MudBlazor", doc);

        var tables = Repo.Files("src/Silo.ProductRecommend.Persistence/Configurations", "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "ToTable\\(\"([^\"]+)\"").Select(m => m.Groups[1].Value)).ToList();
        Assert.True(tables.Count >= 8);
        foreach (var table in tables) Assert.True(doc.Contains(table), $"Docs/architecture-doc.md does not describe the table {table}.");

        var handlers = Repo.Files("src/Silo.ProductRecommend.Application/Features", "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), "record (\\w+?)(?:Command|Query)\\b").Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.True(handlers.Count >= 15);
        foreach (var handler in handlers) Assert.True(doc.Contains(handler), $"Docs/architecture-doc.md does not mention the use case {handler}.");
    }

    [Fact]
    public void Documents_DoNotInstructToUseUserSecrets_AndNoCodeOrProjectUsesThem()
    {
        foreach (var document in Documents)
        {
            var text = Repo.Read(document);
            Assert.DoesNotContain("dotnet user-secrets", text);
            Assert.DoesNotContain("AddUserSecrets", text);
        }

        foreach (var project in Repo.Files("src", "*.csproj")) Assert.DoesNotContain("UserSecretsId", File.ReadAllText(project));
        foreach (var code in Repo.Files("src", "*.cs")) Assert.DoesNotContain("AddUserSecrets", File.ReadAllText(code));
    }
}

/// <summary>The two appsettings.json files are the only place where settings are stored; they must stay consistent.</summary>
public class AppSettingsFileTests
{
    private static IConfiguration Load(string relative) =>
        new ConfigurationBuilder().AddJsonFile(Repo.Path_(relative), optional: false, reloadOnChange: false).Build();

    [Theory]
    [InlineData(Repo.WebSettings)]
    [InlineData(Repo.WorkerSettings)]
    public void FilesAreValidJson_WithComments(string file)
    {
        using var doc = Repo.Json(file);
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
    }

    [Fact]
    public void WebFile_ContainsEverySectionTheApplicationReads()
    {
        using var doc = Repo.Json(Repo.WebSettings);
        var sections = doc.RootElement.EnumerateObject().Select(p => p.Name).ToList();

        foreach (var required in new[] { "Database", "AiRouter", "Embedding", "Llm", "Indexing", "Recommendation", "ImageStorage", "Seed" })
        {
            Assert.Contains(required, sections);
        }
    }

    [Fact]
    public void SharedSections_AreConsistent_BetweenWebAndWorker()
    {
        using var web = Repo.Json(Repo.WebSettings);
        using var worker = Repo.Json(Repo.WorkerSettings);

        foreach (var section in new[] { "Database", "AiRouter", "Embedding", "Indexing", "ImageStorage" })
        {
            var webKeys = web.RootElement.GetProperty(section).EnumerateObject().Select(p => p.Name).Order().ToList();
            var workerKeys = worker.RootElement.GetProperty(section).EnumerateObject().Select(p => p.Name).Order().ToList();
            Assert.Equal(webKeys, workerKeys);
        }

        // The Worker writes the vectors that the Web application searches: the vector space must be identical.
        foreach (var section in new[] { "Embedding", "Indexing" })
        {
            Assert.Equal(Values(web, section), Values(worker, section));
        }
    }

    /// <summary>Property name -> value, ignoring comments and formatting.</summary>
    private static List<string> Values(JsonDocument doc, string section) =>
        doc.RootElement.GetProperty(section).EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => $"{p.Name}={p.Value.GetRawText()}").ToList();

    [Theory]
    [InlineData(Repo.WebSettings)]
    [InlineData(Repo.WorkerSettings)]
    public void SettingsBindToTheirClasses_WithValidValues(string file)
    {
        var config = Load(file);

        var embedding = config.GetSection("Embedding").Get<EmbeddingOptions>()!;
        Assert.Empty(embedding.Validate());
        Assert.True(embedding.Dimensions > 0);

        var indexing = config.GetSection("Indexing").Get<IndexingSettings>()!;
        Assert.True(indexing.MaxAttempts >= 1);
        Assert.True(indexing.LeaseDuration > TimeSpan.Zero);
        Assert.True(indexing.ScanInterval >= TimeSpan.Zero);

        // Model identity is derived from "Embedding" at start-up, exactly as InfrastructureRegistration does.
        indexing.ModelId = embedding.Model;
        indexing.ModelVersion = embedding.ModelVersion;
        indexing.ExpectedDimensions = embedding.Dimensions;
        Assert.Empty(indexing.Validate());

        Assert.False(string.IsNullOrWhiteSpace(config["Database:Provider"]));
        Assert.Contains(config["Database:Provider"]!, new[] { "SqlServer", "Sqlite" });
        Assert.NotNull(config.GetSection("ImageStorage").Get<ImageStorageOptions>());
    }

    [Fact]
    public void WebOnlySections_BindToTheirClasses()
    {
        var config = Load(Repo.WebSettings);

        var recommendation = config.GetSection("Recommendation").Get<RecommendationSettings>()!;
        Assert.Empty(recommendation.Validate());
        Assert.Contains("auto", recommendation.ExplanationLanguage);

        Assert.True(config.GetSection("Llm").Get<LlmOptions>()!.MaxConcurrency >= 1);

        var seed = config.GetSection("Seed").Get<SeedOptions>()!;
        Assert.False(string.IsNullOrWhiteSpace(seed.AdminUserName));
        Assert.NotNull(seed.Users);
    }

    [Fact]
    public void SeedUsers_AreBound_WhenListed()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:Users:0:UserName"] = "ali", ["Seed:Users:0:Password"] = "Al1-Passw0rd",
            ["Seed:Users:1:UserName"] = "sara", ["Seed:Users:1:Password"] = "Sar4-Passw0rd", ["Seed:Users:1:IsAdministrator"] = "true"
        }).Build();

        var seed = config.GetSection("Seed").Get<SeedOptions>()!;

        Assert.Equal(new[] { "ali", "sara" }, seed.Users.Select(u => u.UserName));
        Assert.Equal(new[] { false, true }, seed.Users.Select(u => u.IsAdministrator));
    }
}
