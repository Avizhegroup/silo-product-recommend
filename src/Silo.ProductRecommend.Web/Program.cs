using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using System.Threading.RateLimiting;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Infrastructure;
using Silo.ProductRecommend.Persistence;
using Microsoft.AspNetCore.RateLimiting;
using Silo.ProductRecommend.Web.Components;
using Silo.ProductRecommend.Web.Endpoints;
using Silo.ProductRecommend.Web.Security;

var builder = WebApplication.CreateBuilder(args);
var config = builder.Configuration;

// 1. Database
var database = config.GetSection("Database");
builder.Services.AddPersistence(
    database["Provider"] ?? "SqlServer",
    database["ConnectionString"] ?? throw new InvalidOperationException("Database:ConnectionString is not configured."));

// 2. Identity + cookies
builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(o =>
    {
        o.Password.RequiredLength = 8;
        o.Password.RequireDigit = true;
        o.Password.RequireLowercase = true;
        o.Password.RequireUppercase = true;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
        o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(10);
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/Account/Login";
    o.LogoutPath = "/Account/Logout";
    o.AccessDeniedPath = "/Account/AccessDenied";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = builder.Environment.IsDevelopment() ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromDays(7);
    o.SlidingExpiration = true;

    // API clients must get 401/403, not an HTML redirect to the login page.
    o.Events.OnRedirectToLogin = ctx => ApiAwareRedirect(ctx, StatusCodes.Status401Unauthorized);
    o.Events.OnRedirectToAccessDenied = ctx => ApiAwareRedirect(ctx, StatusCodes.Status403Forbidden);
});

// 3. Application, infrastructure (OpenAI SDK + MAF), options
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config);
var seedOptions = config.GetSection(SeedOptions.SectionName).Get<SeedOptions>() ?? new SeedOptions();

// 4. UI
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization(AppPolicies.Configure);
builder.Services.AddTelerikBlazor();

// 5. API plumbing: safe error responses, per-user rate limiting of the paid search endpoint, health.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddHealthChecks();
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(AppPolicies.SearchRateLimit, http => RateLimitPartition.GetFixedWindowLimiter(
        http.User.Identity?.Name ?? http.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

var app = builder.Build();

// 6. Migrate + seed (idempotent)
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    // The app starts without AI configuration (admin pages keep working); AI calls fail with a clear error instead.
    foreach (var problem in app.Services.GetRequiredService<IndexingSettings>().Validate()
                 .Concat(InfrastructureRegistration.ValidateAiConfiguration(config)))
    {
        logger.LogWarning("{Problem}", problem);
    }

    await DatabaseSeeder.SeedAsync(scope.ServiceProvider, seedOptions, logger);
}

// 7. Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();
app.UseAntiforgery();

app.MapHealthChecks("/health").AllowAnonymous();
app.MapAccountEndpoints();
app.MapRecommendationEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

static Task ApiAwareRedirect(RedirectContext<CookieAuthenticationOptions> context, int apiStatus)
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        context.Response.StatusCode = apiStatus;
    }
    else
    {
        context.Response.Redirect(context.RedirectUri);
    }

    return Task.CompletedTask;
}

/// <summary>Enables <c>WebApplicationFactory&lt;Program&gt;</c> in tests.</summary>
public partial class Program { }
