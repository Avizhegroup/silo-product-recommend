using System.Security.Claims;
using Silo.ProductRecommend.Domain.Enums;

namespace Silo.ProductRecommend.Web.Navigation;

public sealed class NavItem
{
    public string Text { get; init; } = string.Empty;
    public string Url { get; init; } = string.Empty;
    public bool Separator { get; init; }
}

/// <summary>
/// Single source of truth for the sidebar. Visibility mirrors the pages' own [Authorize] attributes (a test enforces
/// that every administrator page is listed and that non-admins never see it); hiding a link is not security.
/// </summary>
public static class NavigationItems
{
    private static readonly NavItem Home = new() { Text = "صفحه اصلی", Url = "/" };
    private static readonly NavItem Recommend = new() { Text = "جستجوی محصول مشابه", Url = "/recommend" };

    private static readonly NavItem[] AdminItems =
    [
        new() { Text = "وضعیت ایندکس محصولات", Url = "/admin/indexing" },
        new() { Text = "ارزیابی کیفیت پیشنهاد", Url = "/admin/evaluation" },
        new() { Text = "پایش و آمار", Url = "/admin/monitoring" }
    ];

    public static IReadOnlyList<NavItem> For(ClaimsPrincipal? user)
    {
        if (user?.Identity?.IsAuthenticated != true) return [];

        var items = new List<NavItem> { Home, Recommend };
        if (user.IsInRole(AppRoles.Administrator))
        {
            items.Add(new NavItem { Separator = true });
            items.AddRange(AdminItems);
        }

        return items;
    }
}
