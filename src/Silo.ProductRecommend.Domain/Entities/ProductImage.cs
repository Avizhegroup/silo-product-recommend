namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>
/// Metadata of one product image stored on the local filesystem. <see cref="ProductId"/> references the
/// existing catalogue (the source of truth); no FK is created because the catalogue schema is not owned here.
/// </summary>
public class ProductImage
{
    public long Id { get; set; }

    /// <summary>Public identifier; internal ids never leak into URLs.</summary>
    public Guid PublicId { get; set; } = Guid.NewGuid();

    public long ProductId { get; set; }

    /// <summary>Path relative to the image storage root. Never an absolute, machine-specific path.</summary>
    public string RelativePath { get; set; } = string.Empty;

    /// <summary>Server-generated file name.</summary>
    public string FileName { get; set; } = string.Empty;

    /// <summary>Lower-case hex SHA-256 of the file content; used to detect changed images.</summary>
    public string ContentHash { get; set; } = string.Empty;

    public int Width { get; set; }
    public int Height { get; set; }
    public string MimeType { get; set; } = string.Empty;
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public bool HasSameContentAs(string contentHash) =>
        string.Equals(ContentHash, contentHash, StringComparison.OrdinalIgnoreCase);

    /// <summary>Replaces the file metadata after the underlying content changed and re-activates the image.</summary>
    public void UpdateContent(string fileName, string contentHash, string mimeType, int width, int height, DateTime now)
    {
        FileName = fileName;
        ContentHash = contentHash;
        MimeType = mimeType;
        Width = width;
        Height = height;
        IsActive = true;
        UpdatedAt = now;
    }

    public void Deactivate(DateTime now)
    {
        IsActive = false;
        UpdatedAt = now;
    }
}
