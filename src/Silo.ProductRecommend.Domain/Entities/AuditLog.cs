namespace Silo.ProductRecommend.Domain.Entities;

/// <summary>Who did what and when, for important administrative mutations.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public string? EntityId { get; set; }
    public string? Details { get; set; }
    public DateTime CreatedAt { get; set; }
}
