using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Persistence;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Tests.Web;

public sealed class DatabaseSeederTests : IDisposable
{
    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly ServiceProvider _provider;

    public DatabaseSeederTests()
    {
        _connection.Open();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(o => o.UseSqlite(_connection));
        services.AddIdentity<ApplicationUser, IdentityRole>().AddEntityFrameworkStores<ApplicationDbContext>();
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureCreated();
    }

    private static readonly SeedOptions Valid = new() { AdminUserName = "admin", AdminPassword = "Adm1n-Passw0rd", AdminFullName = "مدیر" };

    private async Task SeedAsync(SeedOptions options)
    {
        using var scope = _provider.CreateScope();
        await DatabaseSeeder.SeedAsync(scope.ServiceProvider, options, NullLogger.Instance, applyMigrations: false);
    }

    [Fact]
    public async Task CreatesRoleAndAdministrator()
    {
        await SeedAsync(Valid);

        using var scope = _provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = await users.FindByNameAsync("admin");
        Assert.NotNull(admin);
        Assert.Equal("مدیر", admin.FullName);
        Assert.True(await users.IsInRoleAsync(admin, AppRoles.Administrator));
        Assert.True(await users.CheckPasswordAsync(admin, "Adm1n-Passw0rd"));
    }

    [Fact]
    public async Task IsIdempotent()
    {
        await SeedAsync(Valid);
        await SeedAsync(Valid);

        using var scope = _provider.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users.CountAsync());
        Assert.Equal(AppRoles.All.Count, await scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>().Roles.CountAsync());
    }

    [Fact]
    public async Task WithoutCredentials_CreatesRolesButNoUser()
    {
        await SeedAsync(new SeedOptions());

        using var scope = _provider.CreateScope();
        Assert.Equal(0, await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users.CountAsync());
        Assert.True(await scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>().RoleExistsAsync(AppRoles.Administrator));
    }

    [Fact]
    public async Task WeakPassword_FailsLoudly_WithoutEchoingThePassword()
    {
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SeedAsync(new SeedOptions { AdminUserName = "admin", AdminPassword = "x" }));

        Assert.DoesNotContain("\"x\"", ex.Message);
    }

    [Fact]
    public async Task ExistingUser_IsPromotedToAdministrator_WithoutChangingPassword()
    {
        using (var scope = _provider.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.True((await users.CreateAsync(new ApplicationUser { UserName = "admin" }, "Other-Passw0rd")).Succeeded);
        }

        await SeedAsync(Valid);

        using var verify = _provider.CreateScope();
        var manager = verify.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var admin = (await manager.FindByNameAsync("admin"))!;
        Assert.True(await manager.IsInRoleAsync(admin, AppRoles.Administrator));
        Assert.True(await manager.CheckPasswordAsync(admin, "Other-Passw0rd"));
    }

    private static SeedOptions WithUsers(params SeedUser[] users) =>
        new() { AdminUserName = "admin", AdminPassword = "Adm1n-Passw0rd", Users = users.ToList() };

    [Fact]
    public async Task ExtraUsers_AreCreatedWithoutRoles_AndAdministratorsGetTheRole()
    {
        await SeedAsync(WithUsers(
            new SeedUser { UserName = "ali", Password = "Al1-Passw0rd", FullName = "علی" },
            new SeedUser { UserName = "sara", Password = "Sar4-Passw0rd", IsAdministrator = true }));

        using var scope = _provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ali = (await users.FindByNameAsync("ali"))!;
        var sara = (await users.FindByNameAsync("sara"))!;

        Assert.Equal("علی", ali.FullName);
        Assert.True(await users.CheckPasswordAsync(ali, "Al1-Passw0rd"));
        Assert.False(await users.IsInRoleAsync(ali, AppRoles.Administrator));
        Assert.True(await users.IsInRoleAsync(sara, AppRoles.Administrator));
        Assert.Equal(3, await users.Users.CountAsync()); // admin + ali + sara
    }

    [Fact]
    public async Task ExtraUsers_AreCreatedOnce_AndExistingOnesAreNotChanged()
    {
        var options = WithUsers(new SeedUser { UserName = "ali", Password = "Al1-Passw0rd" });
        await SeedAsync(options);
        options.Users[0].Password = "Different-Passw0rd1";
        options.Users[0].IsAdministrator = false;
        await SeedAsync(options);

        using var scope = _provider.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var ali = (await users.FindByNameAsync("ali"))!;
        Assert.True(await users.CheckPasswordAsync(ali, "Al1-Passw0rd"));   // the first password stays
        Assert.Equal(2, await users.Users.CountAsync());
    }

    [Fact]
    public async Task IncompleteUserEntries_AreIgnored()
    {
        await SeedAsync(WithUsers(
            new SeedUser { UserName = "nopassword" },
            new SeedUser { Password = "Al1-Passw0rd" },
            new SeedUser { UserName = " ", Password = " " }));

        using var scope = _provider.CreateScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().Users.CountAsync()); // only admin
    }

    [Fact]
    public async Task ExtraUsers_AreSeeded_EvenWithoutAFirstAdministrator()
    {
        await SeedAsync(new SeedOptions { Users = [new SeedUser { UserName = "ali", Password = "Al1-Passw0rd" }] });

        using var scope = _provider.CreateScope();
        Assert.NotNull(await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().FindByNameAsync("ali"));
    }

    [Fact]
    public async Task AWeakPasswordInTheUsersList_FailsLoudly() =>
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SeedAsync(WithUsers(new SeedUser { UserName = "ali", Password = "weak" })));

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }
}
