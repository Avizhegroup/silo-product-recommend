namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>
/// One embedding vector (one chunk) of one product image. Everything needed to guarantee vector-space
/// consistency is persisted next to the vector (issue #1, section 5.4).
/// </summary>
public class ProductImageEmbedding
{
    public long Id { get; set; }
    public long ProductImageId { get; set; }
    public ProductImage? ProductImage { get; set; }

    /// <summary>Denormalised for efficient filtering by product during retrieval.</summary>
    public long ProductId { get; set; }

    public string ModelId { get; set; } = string.Empty;
    public string ModelVersion { get; set; } = string.Empty;
    public int Dimensions { get; set; }
    public int ChunkIndex { get; set; }

    /// <summary>Little-endian float32 values. Provider-neutral storage; can move to SQL Server VECTOR later.</summary>
    public byte[] Vector { get; set; } = [];

    public string Normalization { get; set; } = string.Empty;
    public string? PreprocessingConfig { get; set; }

    /// <summary>Hash of the image content this vector was computed from.</summary>
    public string SourceContentHash { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
}
