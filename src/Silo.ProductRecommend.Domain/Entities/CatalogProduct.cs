namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>
/// Read-only projection of the EXISTING product catalogue (the source of truth for price, stock and activity).
/// Mapped to the view <c>vw_ProductCatalog</c>; see Docs/sql/vw_ProductCatalog.sql for the column contract.
/// Never written by this application.
/// </summary>
public class CatalogProduct
{
    public long ProductId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Brand { get; set; }
    public string? Category { get; set; }
    public string? Description { get; set; }
    public decimal? Price { get; set; }
    public string? Currency { get; set; }
    public bool InStock { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Optional JSON object of attribute name -> value (e.g. {"color":"black"}).</summary>
    public string? AttributesJson { get; set; }
}
