namespace Silo.ProductRecommend.Infrastructure.Options;

public sealed class ImageStorageOptions
{
    public const string SectionName = "ImageStorage";

    /// <summary>Root folder of product images. Keep it outside wwwroot (issue #1, section 4.1).</summary>
    public string RootPath { get; set; } = string.Empty;
}

public sealed class EmbeddingProviderOptions
{
    public const string SectionName = "EmbeddingProvider";

    public string BaseAddress { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public int TimeoutSeconds { get; set; } = 60;
    public int MaxImageBytes { get; set; } = 20 * 1024 * 1024;
}
