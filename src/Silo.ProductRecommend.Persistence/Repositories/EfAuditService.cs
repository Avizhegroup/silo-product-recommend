using Silo.ProductRecommend.Application.Interfaces;
using Silo.ProductRecommend.Domain.Entities;
using Silo.ProductRecommend.Persistence.Configurations;

namespace Silo.ProductRecommend.Persistence.Repositories;

public sealed class EfAuditService(ApplicationDbContext db, TimeProvider clock) : IAuditService
{
    public async Task WriteAsync(string userName, string action, string entityType, string? entityId, string? details, CancellationToken ct)
    {
        db.AuditLogs.Add(new AuditLog
        {
            UserName = Truncate(string.IsNullOrWhiteSpace(userName) ? "unknown" : userName, 256)!,
            Action = Truncate(action, 100)!,
            EntityType = Truncate(entityType, 100)!,
            EntityId = Truncate(entityId, 100),
            Details = Truncate(details, AuditLogConfiguration.MaxDetailsLength),
            CreatedAt = clock.GetUtcNow().UtcDateTime
        });
        await db.SaveChangesAsync(ct);
    }

    private static string? Truncate(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
