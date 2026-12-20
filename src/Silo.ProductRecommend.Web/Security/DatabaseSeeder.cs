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

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();

        if (string.IsNullOrWhiteSpace(options.AdminUserName) || string.IsNullOrWhiteSpace(options.AdminPassword))
        {
            logger.LogWarning("Seed:AdminUserName / Seed:AdminPassword are not configured; no first administrator was created.");
        }
        else
        {
            await EnsureUserAsync(userManager, options.AdminUserName, options.AdminPassword, options.AdminFullName, isAdministrator: true, logger);
        }

        foreach (var user in options.Users ?? [])
        {
            if (string.IsNullOrWhiteSpace(user.UserName) || string.IsNullOrWhiteSpace(user.Password))
            {
                logger.LogWarning("A Seed:Users entry without UserName or Password was ignored.");
                continue;
            }

            await EnsureUserAsync(userManager, user.UserName, user.Password, user.FullName, user.IsAdministrator, logger);
        }
    }

    private static async Task EnsureUserAsync(
        UserManager<ApplicationUser> userManager, string userName, string password, string? fullName, bool isAdministrator, ILogger logger)
    {
        var user = await userManager.FindByNameAsync(userName);
        if (user is null)
        {
            user = new ApplicationUser { UserName = userName, FullName = fullName, EmailConfirmed = true };
            Ensure(await userManager.CreateAsync(user, password), $"create user '{userName}'");
            logger.LogInformation("User '{UserName}' created.", userName);
        }

        if (isAdministrator && !await userManager.IsInRoleAsync(user, AppRoles.Administrator))
        {
            Ensure(await userManager.AddToRoleAsync(user, AppRoles.Administrator), $"assign administrator role to '{userName}'");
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
