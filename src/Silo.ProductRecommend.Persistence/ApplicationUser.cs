using Microsoft.AspNetCore.Identity;

namespace Silo.ProductRecommend.Persistence;

/// <summary>Lives in Persistence because it derives from <see cref="IdentityUser"/>.</summary>
public class ApplicationUser : IdentityUser
{
    public string? FullName { get; set; }
}
