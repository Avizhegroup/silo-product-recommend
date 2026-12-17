using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.ImageStorage;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure;

public static class InfrastructureRegistration
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<ImageStorageOptions>(configuration.GetSection(ImageStorageOptions.SectionName));
        services.Configure<EmbeddingProviderOptions>(configuration.GetSection(EmbeddingProviderOptions.SectionName));

        services.AddSingleton<IImageStorage, LocalImageStorage>();

        services.AddHttpClient(HttpMultimodalEmbeddingService.HttpClientName, (sp, client) =>
        {
            var o = configuration.GetSection(EmbeddingProviderOptions.SectionName).Get<EmbeddingProviderOptions>()
                    ?? new EmbeddingProviderOptions();
            if (Uri.TryCreate(o.BaseAddress.TrimEnd('/') + "/", UriKind.Absolute, out var baseUri))
            {
                client.BaseAddress = baseUri;
            }

            client.Timeout = TimeSpan.FromSeconds(Math.Max(1, o.TimeoutSeconds));
        });
        services.AddScoped<IMultimodalEmbeddingService, HttpMultimodalEmbeddingService>();

        return services;
    }
}
