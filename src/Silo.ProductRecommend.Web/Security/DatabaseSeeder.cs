using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Persistence;

namespace Silo.ProductRecommend.Web.Security;

/// <summary>Idempotent startup seeding: migrations, roles, default administrator.</summary>
public static class DatabaseSeeder
{
    public static async Task SeedAsync(IServiceProvider services, SeedOptions options, ILogger logger, bool applyMigrations = true)
    {
        if (applyMigrations)
        {
            await services.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();
        }

        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in AppRoles.All)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                Ensure(await roleManager.CreateAsync(new IdentityRole(role)), $"create role {role}");
            }
        }

        if (string.IsNullOrWhiteSpace(options.AdminUserName) || string.IsNullOrWhiteSpace(options.AdminPassword))
        {
            logger.LogWarning("Seed:AdminUserName / Seed:AdminPassword are not configured; no administrator was created.");
            return;
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await userManager.FindByNameAsync(options.AdminUserName);
        if (admin is null)
        {
            admin = new ApplicationUser
            {
                UserName = options.AdminUserName,
                FullName = options.AdminFullName,
                EmailConfirmed = true
            };
            Ensure(await userManager.CreateAsync(admin, options.AdminPassword), "create administrator");
            logger.LogInformation("Administrator '{UserName}' created.", options.AdminUserName);
        }

        if (!await userManager.IsInRoleAsync(admin, AppRoles.Administrator))
        {
            Ensure(await userManager.AddToRoleAsync(admin, AppRoles.Administrator), "assign administrator role");
        }
    }

    private static void Ensure(IdentityResult result, string action)
    {
        if (!result.Succeeded)
        {
            // Identity error descriptions never contain the password.
            throw new InvalidOperationException($"Failed to {action}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
        }
    }
}
