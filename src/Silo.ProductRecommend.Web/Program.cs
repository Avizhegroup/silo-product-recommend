using Microsoft.AspNetCore.Identity;
using MudBlazor.Services;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Infrastructure;
using Silo.ProductRecommend.Persistence;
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
});

// 3. Application, infrastructure, options
var indexingSettings = config.GetSection("Indexing").Get<IndexingSettings>() ?? new IndexingSettings();
builder.Services.AddSingleton(indexingSettings);
builder.Services.AddApplication();
builder.Services.AddInfrastructure(config);
var seedOptions = config.GetSection(SeedOptions.SectionName).Get<SeedOptions>() ?? new SeedOptions();

// 4. UI
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddAuthorization();
builder.Services.AddMudServices();

var app = builder.Build();

// 5. Migrate + seed (idempotent)
using (var scope = app.Services.CreateScope())
{
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
    foreach (var problem in indexingSettings.Validate())
    {
        logger.LogWarning("{Problem}", problem);
    }

    await DatabaseSeeder.SeedAsync(scope.ServiceProvider, seedOptions, logger);
}

// 6. Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapAccountEndpoints();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.Run();

/// <summary>Enables <c>WebApplicationFactory&lt;Program&gt;</c> in tests.</summary>
public partial class Program { }
