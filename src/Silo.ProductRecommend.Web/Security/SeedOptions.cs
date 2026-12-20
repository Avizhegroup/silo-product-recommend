namespace Silo.ProductRecommend.Web.Security;

/// <summary>
/// Accounts created at startup, configured in the "Seed" section of appsettings.json. An account is created once:
/// if the user name already exists nothing about it (password, name, roles other than a requested administrator role)
/// is changed.
/// </summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    /// <summary>The first administrator. Leave the password empty to skip creating it.</summary>
    public string? AdminUserName { get; set; }
    public string? AdminPassword { get; set; }
    public string? AdminFullName { get; set; }

    /// <summary>Additional accounts (customers/staff who use the search page, or more administrators).</summary>
    public List<SeedUser> Users { get; set; } = [];
}

public sealed class SeedUser
{
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? FullName { get; set; }

    /// <summary>When true the account also receives the Administrator role.</summary>
    public bool IsAdministrator { get; set; }
}
