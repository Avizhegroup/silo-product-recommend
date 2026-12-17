namespace Silo.ProductRecommend.Web.Security;

/// <summary>Initial administrator. Values come from user-secrets / environment variables, never from source control.</summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public string? AdminUserName { get; set; }
    public string? AdminPassword { get; set; }
    public string? AdminFullName { get; set; }
}
