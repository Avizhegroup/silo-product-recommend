namespace Silo.ProductRecommend.Domain.Enums;

/// <summary>Role names used by authorization. Extend here, never use string literals elsewhere.</summary>
public static class AppRoles
{
    public const string Administrator = "Administrator";

    public static readonly IReadOnlyList<string> All = [Administrator];
}
