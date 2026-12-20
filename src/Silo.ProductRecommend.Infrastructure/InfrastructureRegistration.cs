using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OpenAI;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.ImageStorage;
using Silo.ProductRecommend.Infrastructure.Llm;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure;

public static class InfrastructureRegistration
{
    /// <summary>
    /// Registers storage, the OpenAI-SDK embedding adapter, the MAF agents and every settings object.
    /// All connection data comes from appsettings (<c>AiRouter</c>, <c>Embedding</c>, <c>Llm</c>); the model id,
    /// version and dimensions in <see cref="IndexingSettings"/> are derived from <c>Embedding</c> so they cannot drift.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        var router = configuration.GetSection(AiRouterOptions.SectionName).Get<AiRouterOptions>() ?? new AiRouterOptions();
        var embedding = configuration.GetSection(EmbeddingOptions.SectionName).Get<EmbeddingOptions>() ?? new EmbeddingOptions();
        var llm = configuration.GetSection(LlmOptions.SectionName).Get<LlmOptions>() ?? new LlmOptions();

        services.Configure<ImageStorageOptions>(configuration.GetSection(ImageStorageOptions.SectionName));
        services.AddSingleton<IImageStorage, LocalImageStorage>();
        services.AddSingleton<IProductImageScanner, LocalImageScanner>();

        services.AddSingleton(router);
        services.AddSingleton(embedding);
        services.AddSingleton(llm);
        services.AddSingleton(BuildIndexingSettings(configuration, embedding));
        services.AddSingleton(configuration.GetSection("Recommendation").Get<RecommendationSettings>() ?? new RecommendationSettings());

        // Created lazily so the app can start (and show its admin pages) before the router is configured.
        services.AddSingleton<OpenAIClient>(sp => OpenAiClientFactory.Create(sp.GetRequiredService<AiRouterOptions>()));

        services.AddSingleton(new EmbeddingGate(embedding.MaxConcurrency));
        services.AddSingleton(new LlmGate(llm.MaxConcurrency));
        services.AddSingleton<IMultimodalEmbeddingService, OpenAiMultimodalEmbeddingService>();

        services.AddSingleton<IChatAgentRunner, MafChatAgentRunner>();
        services.AddSingleton<IRequirementsExtractor, MafRequirementsExtractor>();
        services.AddSingleton<ICandidateReranker, MafCandidateReranker>();

        return services;
    }

    /// <summary>
    /// All configuration problems of the AI-related sections (empty when usable). The indexing worker only needs the
    /// embedding model, so it passes <paramref name="includeLlm"/> = false.
    /// </summary>
    public static IReadOnlyList<string> ValidateAiConfiguration(IConfiguration configuration, bool includeLlm = true)
    {
        var problems = new List<string>();
        problems.AddRange((configuration.GetSection(AiRouterOptions.SectionName).Get<AiRouterOptions>() ?? new()).Validate());
        problems.AddRange((configuration.GetSection(EmbeddingOptions.SectionName).Get<EmbeddingOptions>() ?? new()).Validate());
        if (includeLlm) problems.AddRange((configuration.GetSection(LlmOptions.SectionName).Get<LlmOptions>() ?? new()).Validate());
        problems.AddRange((configuration.GetSection("Recommendation").Get<RecommendationSettings>() ?? new()).Validate());
        return problems;
    }

    internal static IndexingSettings BuildIndexingSettings(IConfiguration configuration, EmbeddingOptions embedding)
    {
        var settings = configuration.GetSection("Indexing").Get<IndexingSettings>() ?? new IndexingSettings();
        settings.ModelId = embedding.Model;
        settings.ModelVersion = embedding.ModelVersion;
        settings.ExpectedDimensions = embedding.Dimensions;
        settings.Normalization = "L2";
        settings.PreprocessingConfig = $"input_type(image)={embedding.ImageInputType};input_type(query)={embedding.QueryInputType}";
        return settings;
    }
}
