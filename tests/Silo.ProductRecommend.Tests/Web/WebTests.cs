using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Web.Components.Pages;
using Silo.ProductRecommend.Web.Components.Pages.Account;
using Silo.ProductRecommend.Web.Components.Pages.Admin;
using Silo.ProductRecommend.Web.Helpers;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Tests.Web;

public class ReturnUrlHelperTests
{
    [Theory]
    [InlineData("/")]
    [InlineData("/admin/indexing")]
    [InlineData("/admin/indexing?x=1")]
    public void LocalUrls_AreSafe(string url) => Assert.True(ReturnUrlHelper.IsSafe(url));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("https://evil.example")]
    [InlineData("//evil.example")]
    [InlineData("/\\evil.example")]
    [InlineData("javascript:alert(1)")]
    [InlineData("admin/indexing")]
    [InlineData("/ok\r\nSet-Cookie: x=1")]
    public void ExternalOrMalformedUrls_AreRejected(string? url) => Assert.False(ReturnUrlHelper.IsSafe(url));

    [Fact]
    public void GetSafe_FallsBackForUnsafeUrls()
    {
        Assert.Equal("/", ReturnUrlHelper.GetSafe("//evil.example"));
        Assert.Equal("/home", ReturnUrlHelper.GetSafe("https://evil.example", "/home"));
        Assert.Equal("/admin/indexing", ReturnUrlHelper.GetSafe("/admin/indexing"));
    }
}

public class PersianDateFormatterTests
{
    [Fact]
    public void FormatsJalaliDateAndTime()
    {
        var text = PersianDateFormatter.Format(new DateTime(2026, 12, 17, 12, 30, 0, DateTimeKind.Utc), TimeZoneInfo.Utc);

        Assert.Matches(@"^1405/\d{2}/\d{2} 12:30$", text);
    }

    [Fact]
    public void ConvertsToTheGivenTimeZone_BeforeFormatting()
    {
        var tehran = TimeZoneInfo.CreateCustomTimeZone("test-tehran", TimeSpan.FromHours(3.5), "t", "t");

        var text = PersianDateFormatter.Format(new DateTime(2026, 12, 17, 20, 30, 0, DateTimeKind.Utc), tehran);

        Assert.EndsWith(" 00:00", text);
    }

    [Fact]
    public void NullTimestamp_UsesPlaceholder()
    {
        Assert.Equal("-", PersianDateFormatter.Format((DateTime?)null));
        Assert.Equal("—", PersianDateFormatter.Format((DateTime?)null, "—"));
    }
}

public class PersianLabelsTests
{
    [Fact]
    public void EveryJobStatus_HasAPersianLabel() =>
        Assert.All(Enum.GetValues<IndexingJobStatus>(), s => Assert.NotEqual(s.ToString(), PersianLabels.JobStatus(s)));

    [Fact]
    public void EveryJobType_HasAPersianLabel() =>
        Assert.All(Enum.GetValues<IndexingJobType>(), t => Assert.NotEqual(t.ToString(), PersianLabels.JobType(t)));
}

/// <summary>Authorization rules are part of the contract; a forgotten attribute must fail a test, not production.</summary>
public class PageAccessTests
{
    [Fact]
    public void IndexingStatusPage_IsRestrictedToAdministrators()
    {
        var type = typeof(IndexingStatus);

        Assert.Equal("/admin/indexing", type.GetCustomAttribute<RouteAttribute>()!.Template);
        var authorize = Assert.Single(type.GetCustomAttributes<AuthorizeAttribute>());
        Assert.Equal(AppRoles.Administrator, authorize.Roles);
    }

    [Fact]
    public void LoginAndAccessDenied_AreAnonymous()
    {
        Assert.NotNull(typeof(Login).GetCustomAttribute<AllowAnonymousAttribute>());
        Assert.NotNull(typeof(AccessDenied).GetCustomAttribute<AllowAnonymousAttribute>());
    }

    [Fact]
    public void HomePage_RequiresLogin_ButNoSpecificRole()
    {
        var authorize = Assert.Single(typeof(Home).GetCustomAttributes<AuthorizeAttribute>());
        Assert.Null(authorize.Roles);
    }

    [Fact]
    public void EveryRoutablePage_DeclaresItsAccessExplicitly()
    {
        var pages = typeof(Program).Assembly.GetTypes()
            .Where(t => t.GetCustomAttributes<RouteAttribute>().Any())
            .ToList();

        Assert.NotEmpty(pages);
        foreach (var page in pages)
        {
            var declared = page.GetCustomAttributes<AuthorizeAttribute>().Any() || page.GetCustomAttribute<AllowAnonymousAttribute>() is not null;
            Assert.True(declared, $"{page.FullName} has a @page route but neither [Authorize] nor [AllowAnonymous].");
        }
    }

    [Fact]
    public void NavMenu_ShowsTheAdminLink_OnlyInsideTheAdministratorBlock()
    {
        var navMenu = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "src", "Silo.ProductRecommend.Web", "Components", "Layout", "NavMenu.razor"));

        var blockStart = navMenu.IndexOf("<AuthorizeView Roles=\"@AppRoles.Administrator\">", StringComparison.Ordinal);
        var link = navMenu.IndexOf("href=\"/admin/indexing\"", StringComparison.OrdinalIgnoreCase);
        var blockEnd = navMenu.IndexOf("</AuthorizeView>", StringComparison.Ordinal);

        Assert.True(blockStart >= 0, "Administrator AuthorizeView block is missing.");
        Assert.True(blockStart < link && link < blockEnd, "The /admin/indexing link must be inside the Administrator AuthorizeView.");
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Silo.ProductRecommend.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("Repository root (Silo.ProductRecommend.slnx) not found.");
    }
}
