using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Web.Security;

/// <summary>Authorization policy and rate-limit names. Use these constants, never string literals.</summary>
public static class AppPolicies
{
    /// <summary>Any signed-in user (customer-facing features).</summary>
    public const string SignedIn = "SignedIn";

    /// <summary>Administrative endpoints, authorized separately from customer endpoints.</summary>
    public const string AdminOnly = "AdminOnly";

    public const string SearchRateLimit = "search";

    public static void Configure(Microsoft.AspNetCore.Authorization.AuthorizationOptions options)
    {
        options.AddPolicy(SignedIn, p => p.RequireAuthenticatedUser());
        options.AddPolicy(AdminOnly, p => p.RequireAuthenticatedUser().RequireRole(AppRoles.Administrator));
    }
}
