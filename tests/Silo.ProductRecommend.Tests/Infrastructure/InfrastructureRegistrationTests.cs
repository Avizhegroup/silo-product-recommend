using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.Llm;

namespace Silo.ProductRecommend.Tests.Infrastructure;

public class InfrastructureRegistrationTests
{
    private static IConfiguration Config(Dictionary<string, string?>? extra = null)
    {
        var values = new Dictionary<string, string?>
        {
            ["AiRouter:BaseAddress"] = "https://router.test/v1",
            ["AiRouter:ApiKey"] = "secret",
            ["Embedding:Model"] = "vendor/model",
            ["Embedding:ModelVersion"] = "v7",
            ["Embedding:Dimensions"] = "1024",
            ["Llm:Model"] = "claude-x",
            ["Indexing:MaxAttempts"] = "9",
            ["Indexing:ModelId"] = "MUST-BE-OVERRIDDEN",
            ["Recommendation:DefaultPageSize"] = "7"
        };
        foreach (var (k, v) in extra ?? new Dictionary<string, string?>()) values[k] = v;
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static ServiceProvider Build(IConfiguration config)
    {
        var services = new ServiceCollection();
        services.AddInfrastructure(config);
        return services.BuildServiceProvider();
    }

    [Fact]
    public void IndexingSettings_AreDerivedFromTheEmbeddingSection_SoTheyCannotDrift()
    {
        using var sp = Build(Config());

        var settings = sp.GetRequiredService<IndexingSettings>();
        Assert.Equal("vendor/model", settings.ModelId);       // not "MUST-BE-OVERRIDDEN"
        Assert.Equal("v7", settings.ModelVersion);
        Assert.Equal(1024, settings.ExpectedDimensions);
        Assert.Equal("L2", settings.Normalization);
        Assert.Contains("document", settings.PreprocessingConfig);
        Assert.Equal(9, settings.MaxAttempts);                 // job behaviour still comes from "Indexing"
        Assert.Empty(settings.Validate());
    }

    [Fact]
    public void RecommendationSettings_AreBound() =>
        Assert.Equal(7, Build(Config()).GetRequiredService<RecommendationSettings>().DefaultPageSize);

    [Fact]
    public void Ports_ResolveToTheOpenAiAndMafImplementations()
    {
        using var sp = Build(Config());

        Assert.IsType<OpenAiMultimodalEmbeddingService>(sp.GetRequiredService<IMultimodalEmbeddingService>());
        Assert.IsType<MafRequirementsExtractor>(sp.GetRequiredService<IRequirementsExtractor>());
        Assert.IsType<MafCandidateReranker>(sp.GetRequiredService<ICandidateReranker>());
        Assert.IsType<MafChatAgentRunner>(sp.GetRequiredService<IChatAgentRunner>());
        Assert.IsType<Silo.ProductRecommend.Infrastructure.ImageStorage.LocalImageScanner>(sp.GetRequiredService<IProductImageScanner>());
    }

    [Fact]
    public void ValidConfiguration_HasNoProblems() =>
        Assert.Empty(InfrastructureRegistration.ValidateAiConfiguration(Config()));

    [Fact]
    public void MissingRouterAndLlm_AreReported_ButTheWorkerCanSkipTheLlm()
    {
        var empty = new ConfigurationBuilder().Build();

        var all = InfrastructureRegistration.ValidateAiConfiguration(empty);
        var workerOnly = InfrastructureRegistration.ValidateAiConfiguration(empty, includeLlm: false);

        Assert.Contains(all, p => p.Contains("AiRouter:BaseAddress"));
        Assert.Contains(all, p => p.Contains("AiRouter:ApiKey"));
        Assert.Contains(all, p => p.Contains("Llm:Model"));
        Assert.DoesNotContain(workerOnly, p => p.Contains("Llm:Model"));
        Assert.Contains(workerOnly, p => p.Contains("AiRouter:ApiKey"));
    }

    [Theory]
    [InlineData("Embedding:Dimensions", "0")]
    [InlineData("Embedding:Model", " ")]
    [InlineData("Recommendation:MaxPageSize", "0")]
    public void InvalidValues_AreReported(string key, string value) =>
        Assert.NotEmpty(InfrastructureRegistration.ValidateAiConfiguration(Config(new() { [key] = value })));
}
