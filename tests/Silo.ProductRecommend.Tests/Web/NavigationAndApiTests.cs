using System.Reflection;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Exceptions;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Web.Endpoints;
using Silo.ProductRecommend.Web.Navigation;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Tests.Web;

internal static class TestUsers
{
    public static ClaimsPrincipal Anonymous() => new(new ClaimsIdentity());

    public static ClaimsPrincipal Customer(string name = "alice") => Create(name);

    public static ClaimsPrincipal Admin(string name = "root") => Create(name, AppRoles.Administrator);

    private static ClaimsPrincipal Create(string name, params string[] roles)
    {
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, name), .. roles.Select(r => new Claim(ClaimTypes.Role, r))],
            authenticationType: "test", nameType: ClaimTypes.Name, roleType: ClaimTypes.Role);
        return new ClaimsPrincipal(identity);
    }
}

public class NavigationItemsTests
{
    [Fact]
    public void AnonymousUsers_SeeNoMenu() => Assert.Empty(NavigationItems.For(TestUsers.Anonymous()));

    [Fact]
    public void NullPrincipal_SeesNoMenu() => Assert.Empty(NavigationItems.For(null));

    [Fact]
    public void SignedInUsers_SeeOnlyNonAdminLinks()
    {
        var urls = NavigationItems.For(TestUsers.Customer()).Where(i => !i.Separator).Select(i => i.Url).ToList();

        Assert.Equal(new[] { "/", "/recommend" }, urls);
    }

    [Fact]
    public void Administrators_SeeTheAdminLinksToo()
    {
        var urls = NavigationItems.For(TestUsers.Admin()).Where(i => !i.Separator).Select(i => i.Url).ToList();

        Assert.Contains("/admin/indexing", urls);
        Assert.Contains("/admin/evaluation", urls);
        Assert.Contains("/admin/monitoring", urls);
        Assert.Contains("/recommend", urls);
    }

    [Fact]
    public void EveryAdministratorPage_IsInTheSidebar_AndNoOneElseSeesIt()
    {
        var adminPages = typeof(Program).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<RouteAttribute>() is not null)
            .Where(t => t.GetCustomAttributes<AuthorizeAttribute>().Any(a => a.Roles == AppRoles.Administrator))
            .Select(t => t.GetCustomAttribute<RouteAttribute>()!.Template)
            .ToList();
        Assert.NotEmpty(adminPages);

        var adminMenu = NavigationItems.For(TestUsers.Admin()).Select(i => i.Url).ToHashSet();
        var customerMenu = NavigationItems.For(TestUsers.Customer()).Select(i => i.Url).ToHashSet();

        foreach (var route in adminPages)
        {
            Assert.True(adminMenu.Contains(route), $"Administrator page {route} has no sidebar link.");
            Assert.False(customerMenu.Contains(route), $"Administrator page {route} is visible to non-administrators.");
        }
    }

    [Fact]
    public void EveryLink_PointsToARealPage()
    {
        var routes = typeof(Program).Assembly.GetTypes()
            .Select(t => t.GetCustomAttribute<RouteAttribute>()?.Template)
            .Where(r => r is not null)
            .ToHashSet();

        foreach (var item in NavigationItems.For(TestUsers.Admin()).Where(i => !i.Separator))
        {
            Assert.True(routes.Contains(item.Url), $"Sidebar link {item.Url} has no page.");
        }
    }
}

public class AppPoliciesTests
{
    private static IAuthorizationService Create()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization(AppPolicies.Configure);
        return services.BuildServiceProvider().GetRequiredService<IAuthorizationService>();
    }

    [Theory]
    [InlineData("anonymous", false, false)]
    [InlineData("customer", true, false)]
    [InlineData("admin", true, true)]
    public async Task PoliciesSeparateCustomersFromAdministrators(string who, bool signedIn, bool admin)
    {
        var user = who switch { "admin" => TestUsers.Admin(), "customer" => TestUsers.Customer(), _ => TestUsers.Anonymous() };
        var auth = Create();

        Assert.Equal(signedIn, (await auth.AuthorizeAsync(user, null, AppPolicies.SignedIn)).Succeeded);
        Assert.Equal(admin, (await auth.AuthorizeAsync(user, null, AppPolicies.AdminOnly)).Succeeded);
    }
}

public class RecommendationRequestBinderTests
{
    private static readonly RecommendationSettings Settings = new() { DefaultPageSize = 10, MaxQueryImageBytes = 100 };

    private static HttpRequest JsonRequest(string json)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return context.Request;
    }

    private static FormCollection Form(Dictionary<string, string> fields, IFormFile? file = null) =>
        new(fields.ToDictionary(f => f.Key, f => new Microsoft.Extensions.Primitives.StringValues(f.Value)),
            file is null ? new FormFileCollection() : new FormFileCollection { file });

    private static IFormFile File(byte[] bytes, string name = "image") =>
        new FormFile(new MemoryStream(bytes), 0, bytes.Length, name, "photo.jpg");

    [Fact]
    public async Task Json_MapsQueryFiltersAndPaging()
    {
        var request = JsonRequest("""
            {"query":"black shoes","filters":{"maxPrice":3000000,"currency":"IRR","inStockOnly":true,"excludedBrands":["X"]},"page":2,"pageSize":5}
            """);

        var command = await RecommendationRequestBinder.BindAsync(request, "alice", Settings, default);

        Assert.Equal("black shoes", command.QueryText);
        Assert.Equal(3000000m, command.Filters.MaxPrice);
        Assert.Equal("IRR", command.Filters.Currency);
        Assert.True(command.Filters.InStockOnly);
        Assert.Equal(new[] { "X" }, command.Filters.Excluded);
        Assert.Equal((2, 5, "alice"), (command.Page, command.PageSize, command.RequestedBy));
        Assert.Null(command.Image);
    }

    [Fact]
    public async Task Json_DefaultsPagingFromSettings()
    {
        var command = await RecommendationRequestBinder.BindAsync(JsonRequest("""{"query":"x"}"""), "u", Settings, default);

        Assert.Equal((1, 10), (command.Page, command.PageSize));
        Assert.Equal(RecommendationFiltersNone, command.Filters.MaxPrice);
    }

    private static readonly decimal? RecommendationFiltersNone = null;

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("{ not json")]
    public async Task Json_BadBodies_AreValidationErrors(string body) =>
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            RecommendationRequestBinder.BindAsync(JsonRequest(body), "u", Settings, default));

    [Fact]
    public async Task Form_ReadsTextImageAndFilters()
    {
        var form = Form(new()
        {
            ["query"] = "red bag", ["maxPrice"] = "250.5", ["minPrice"] = "10", ["currency"] = "USD",
            ["inStockOnly"] = "true", ["excludedBrands"] = "A, B,C", ["page"] = "3", ["pageSize"] = "4"
        }, File([0xFF, 0xD8, 0xFF, 1, 2]));

        var command = await RecommendationRequestBinder.BindFormAsync(form, "bob", Settings, default);

        Assert.Equal("red bag", command.QueryText);
        Assert.Equal(new byte[] { 0xFF, 0xD8, 0xFF, 1, 2 }, command.Image);
        Assert.Equal(250.5m, command.Filters.MaxPrice);
        Assert.Equal(10m, command.Filters.MinPrice);
        Assert.Equal("USD", command.Filters.Currency);
        Assert.True(command.Filters.InStockOnly);
        Assert.Equal(new[] { "A", "B", "C" }, command.Filters.Excluded);
        Assert.Equal((3, 4), (command.Page, command.PageSize));
    }

    [Fact]
    public async Task Form_WithoutOptionalFields_UsesDefaults()
    {
        var command = await RecommendationRequestBinder.BindFormAsync(Form(new() { ["query"] = "x" }), "u", Settings, default);

        Assert.Equal((1, 10), (command.Page, command.PageSize));
        Assert.False(command.Filters.InStockOnly);
        Assert.Null(command.Image);
    }

    [Theory]
    [InlineData("maxPrice", "abc")]
    [InlineData("minPrice", "1,5x")]
    [InlineData("page", "-1")]
    [InlineData("pageSize", "ten")]
    [InlineData("inStockOnly", "maybe")]
    public async Task Form_MalformedNumbersAndBooleans_AreValidationErrors(string field, string value) =>
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            RecommendationRequestBinder.BindFormAsync(Form(new() { ["query"] = "x", [field] = value }), "u", Settings, default));

    [Fact]
    public async Task Form_OversizedImage_IsRejectedBeforeItIsRead() =>
        await Assert.ThrowsAsync<RequestValidationException>(() =>
            RecommendationRequestBinder.BindFormAsync(Form(new() { ["query"] = "x" }, File(new byte[101])), "u", Settings, default));
}

public class ApiExceptionHandlerTests
{
    private static async Task<(bool Handled, int Status, JsonElement Body)> RunAsync(Exception ex, string path = "/api/product-recommendations/search")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Response.Body = new MemoryStream();
        context.Items[CorrelationIdMiddleware.HeaderName] = "corr-1";

        var handled = await new ApiExceptionHandler(NullLogger<ApiExceptionHandler>.Instance).TryHandleAsync(context, ex, default);

        context.Response.Body.Position = 0;
        var text = await new StreamReader(context.Response.Body).ReadToEndAsync();
        var body = text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone();
        return (handled, context.Response.StatusCode, body);
    }

    [Fact]
    public async Task ValidationErrors_Become400_WithTheirMessage()
    {
        var (handled, status, body) = await RunAsync(new RequestValidationException("Provide a text query, an image, or both."));

        Assert.True(handled);
        Assert.Equal(400, status);
        Assert.Equal("Provide a text query, an image, or both.", body.GetProperty("detail").GetString());
        Assert.Equal("corr-1", body.GetProperty("correlationId").GetString());
    }

    [Theory]
    [InlineData(true, 503)]
    [InlineData(false, 502)]
    public async Task EmbeddingProviderFailures_Become5xx_WithoutInternalDetails(bool transient, int expected)
    {
        var (_, status, body) = await RunAsync(new EmbeddingProviderException("router said: secret-key-abc", transient));

        Assert.Equal(expected, status);
        Assert.DoesNotContain("secret-key-abc", body.GetRawText());
    }

    [Fact]
    public async Task UnexpectedErrors_Become500_WithNoDetails()
    {
        var (_, status, body) = await RunAsync(new InvalidOperationException("connection string: Server=prod;Password=hunter2"));

        Assert.Equal(500, status);
        Assert.DoesNotContain("hunter2", body.GetRawText());
        Assert.False(body.TryGetProperty("detail", out var detail) && detail.ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task NonApiPaths_AreLeftToTheDefaultHandler()
    {
        var (handled, _, _) = await RunAsync(new InvalidOperationException("x"), path: "/admin/indexing");

        Assert.False(handled);
    }

    [Fact]
    public void Map_CoversTheMainCases()
    {
        Assert.Equal(400, ApiExceptionHandler.Map(new RequestValidationException("x")).Status);
        Assert.Equal(502, ApiExceptionHandler.Map(new IndexingFailureException("x", false)).Status);
        Assert.Equal(500, ApiExceptionHandler.Map(new Exception()).Status);
    }
}

public class CorrelationIdMiddlewareTests
{
    private static async Task<DefaultHttpContext> RunAsync(string? incoming)
    {
        var context = new DefaultHttpContext();
        if (incoming is not null) context.Request.Headers[CorrelationIdMiddleware.HeaderName] = incoming;

        await new CorrelationIdMiddleware(_ => Task.CompletedTask, NullLogger<CorrelationIdMiddleware>.Instance).InvokeAsync(context);
        return context;
    }

    [Fact]
    public async Task SafeIncomingIds_AreEchoed()
    {
        var context = await RunAsync("abc-123_X");

        Assert.Equal("abc-123_X", context.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString());
        Assert.Equal("abc-123_X", context.Items[CorrelationIdMiddleware.HeaderName]);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("has space")]
    [InlineData("<script>")]
    public async Task MissingOrUnsafeIds_AreReplacedByAGeneratedOne(string? incoming)
    {
        var context = await RunAsync(incoming);

        var id = context.Response.Headers[CorrelationIdMiddleware.HeaderName].ToString();
        Assert.NotEmpty(id);
        Assert.NotEqual(incoming, id);
        Assert.True(CorrelationIdMiddleware.IsSafe(id));
    }

    [Theory]
    [InlineData("line\r\nSet-Cookie: x=1")]
    [InlineData("a b")]
    [InlineData("")]
    [InlineData("ünï")]
    public void HeaderInjectionAndOddCharacters_AreUnsafe(string value) => Assert.False(CorrelationIdMiddleware.IsSafe(value));

    [Fact]
    public void TooLongIds_AreUnsafe() => Assert.False(CorrelationIdMiddleware.IsSafe(new string('a', 65)));
}

public class PersianLabelsRecommendationTests
{
    [Theory]
    [InlineData("TextOnly")]
    [InlineData("ImageOnly")]
    [InlineData("TextAndImage")]
    public void EveryRecommendationMode_HasAPersianLabel(string mode) =>
        Assert.NotEqual(mode, Silo.ProductRecommend.Web.Helpers.PersianLabels.Mode(mode));

    [Theory]
    [InlineData("requirements_extraction_failed")]
    [InlineData("rerank_failed")]
    public void EveryPipelineWarning_HasAFriendlyPersianMessage(string code) =>
        Assert.NotEqual(code, Silo.ProductRecommend.Web.Helpers.PersianLabels.Warning(code));

    [Fact]
    public void KnownWarningCodes_MatchThePipeline()
    {
        Assert.Equal("requirements_extraction_failed", Silo.ProductRecommend.Application.Services.PipelineWarnings.RequirementsFailed);
        Assert.Equal("rerank_failed", Silo.ProductRecommend.Application.Services.PipelineWarnings.RerankFailed);
    }
}
