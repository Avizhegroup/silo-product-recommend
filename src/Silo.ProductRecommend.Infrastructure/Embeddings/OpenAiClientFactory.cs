using System.ClientModel;
using System.ClientModel.Primitives;
using OpenAI;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.Embeddings;

/// <summary>Creates the one OpenAI SDK client pointed at the configured router.</summary>
public static class OpenAiClientFactory
{
    /// <param name="httpClient">Optional transport override (used by tests to avoid real network calls).</param>
    public static OpenAIClient Create(AiRouterOptions options, HttpClient? httpClient = null)
    {
        var clientOptions = new OpenAIClientOptions
        {
            Endpoint = new Uri(options.BaseAddress),
            NetworkTimeout = TimeSpan.FromSeconds(Math.Max(1, options.TimeoutSeconds)),
            RetryPolicy = new ClientRetryPolicy(Math.Max(0, options.MaxRetries))
        };

        if (httpClient is not null)
        {
            clientOptions.Transport = new HttpClientPipelineTransport(httpClient);
        }

        return new OpenAIClient(new ApiKeyCredential(options.ApiKey), clientOptions);
    }
}
