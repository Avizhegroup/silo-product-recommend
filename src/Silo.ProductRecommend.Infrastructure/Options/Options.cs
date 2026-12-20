namespace Silo.ProductRecommend.Infrastructure.Options;

public sealed class ImageStorageOptions
{
    public const string SectionName = "ImageStorage";

    /// <summary>Root folder of product images. Keep it outside wwwroot (issue #1, section 4.1).</summary>
    public string RootPath { get; set; } = string.Empty;

    /// <summary>Files larger than this are skipped by the folder scan (and would be rejected by the embedding adapter anyway).</summary>
    public long MaxFileBytes { get; set; } = 20 * 1024 * 1024;
}

/// <summary>
/// The single OpenAI-compatible router that serves BOTH the embedding model and the LLM.
/// <c>BaseAddress</c> is the router's OpenAI base URL (the part before <c>/embeddings</c> and <c>/chat/completions</c>,
/// usually ending in <c>/v1</c>).
/// </summary>
public sealed class AiRouterOptions
{
    public const string SectionName = "AiRouter";

    public string BaseAddress { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 60;
    public int MaxRetries { get; set; } = 2;

    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (!Uri.TryCreate(BaseAddress, UriKind.Absolute, out _)) problems.Add("AiRouter:BaseAddress must be an absolute URL.");
        if (string.IsNullOrWhiteSpace(ApiKey)) problems.Add("AiRouter:ApiKey is not configured.");
        return problems;
    }
}

public sealed class EmbeddingProviderOptions
{
    public const string SectionName = "EmbeddingProvider";

    public string Model { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public int MaxImageBytes { get; set; } = 20 * 1024 * 1024;
}

public sealed class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    public string Model { get; set; } = "perplexity/pplx-embed-v2-context-9b";

    /// <summary>
    /// Identifies the vector space. The router does not report a model version, so YOU own it: change this value
    /// whenever the model, the dimensions or the preprocessing change; images are then re-indexed automatically.
    /// </summary>
    public string ModelVersion { get; set; } = "v2-context-9b-d1024";

    public int Dimensions { get; set; } = 1024;

    /// <summary>Sent as <c>input_type</c> for images and for queries. Leave empty if the router rejects the field.</summary>
    public string ImageInputType { get; set; } = "document";
    public string QueryInputType { get; set; } = "query";

    public int MaxImageBytes { get; set; } = 20 * 1024 * 1024;
    public int MaxConcurrency { get; set; } = 4;

    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Model)) problems.Add("Embedding:Model is not configured.");
        if (string.IsNullOrWhiteSpace(ModelVersion)) problems.Add("Embedding:ModelVersion is not configured.");
        if (Dimensions <= 0) problems.Add("Embedding:Dimensions must be positive.");
        if (MaxConcurrency < 1) problems.Add("Embedding:MaxConcurrency must be at least 1.");
        return problems;
    }
}

public sealed class LlmOptions
{
    public const string SectionName = "Llm";

    /// <summary>The router's model id of the Claude model used for requirements and re-ranking.</summary>
    public string Model { get; set; } = string.Empty;

    public int MaxConcurrency { get; set; } = 2;

    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Model)) problems.Add("Llm:Model is not configured.");
        if (MaxConcurrency < 1) problems.Add("Llm:MaxConcurrency must be at least 1.");
        return problems;
    }
}
