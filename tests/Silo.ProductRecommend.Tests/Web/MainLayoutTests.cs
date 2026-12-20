using System.Security.Claims;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Silo.ProductRecommend.Web.Components.Layout;

namespace Silo.ProductRecommend.Tests.Web;

public class MainLayoutTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RendersPageBody_ForAnonymousAndSignedInUsers(bool signedIn)
    {
        var user = signedIn ? TestUsers.Customer() : TestUsers.Anonymous();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAuthorization();
        services.AddTelerikBlazor();
        services.AddSingleton<AuthenticationStateProvider>(new TestAuthenticationStateProvider(user));
        services.AddSingleton<NavigationManager, TestNavigationManager>();
        services.AddSingleton<IJSRuntime, TestJsRuntime>();
        await using var provider = services.BuildServiceProvider();
        await using var renderer = new HtmlRenderer(provider, provider.GetRequiredService<ILoggerFactory>());

        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(LayoutHost.User)] = user });
            var result = await renderer.RenderComponentAsync<LayoutHost>(parameters);
            return result.ToHtmlString();
        });

        Assert.Contains("layout-test-body", html);
        if (signedIn)
            Assert.Contains("k-drawer", html);
        else
            Assert.DoesNotContain("k-drawer", html);
    }

    private sealed class TestAuthenticationStateProvider(ClaimsPrincipal user) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(user));
    }

    private sealed class TestNavigationManager : NavigationManager
    {
        public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");
    }

    private sealed class TestJsRuntime : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => throw new NotSupportedException();
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => throw new NotSupportedException();
    }

    public sealed class LayoutHost : ComponentBase
    {
        [Parameter] public ClaimsPrincipal User { get; set; } = new();

        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<CascadingValue<Task<AuthenticationState>>>(0);
            builder.AddAttribute(1, "Value", Task.FromResult(new AuthenticationState(User)));
            builder.AddAttribute(2, "ChildContent", (RenderFragment)(child =>
            {
                child.OpenComponent<MainLayout>(0);
                child.AddAttribute(1, "Body", (RenderFragment)(body => body.AddContent(0, "layout-test-body")));
                child.CloseComponent();
            }));
            builder.CloseComponent();
        }
    }
}
