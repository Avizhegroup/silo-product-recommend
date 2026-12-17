using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Silo.ProductRecommend.Persistence;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Web.Endpoints;

public sealed class LoginForm
{
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string? ReturnUrl { get; set; }
}

public static class AccountEndpoints
{
    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        // Blazor Server circuits cannot set cookies over SignalR, so sign-in is a plain HTTP form POST.
        // [FromForm] binding makes ASP.NET Core validate the anti-forgery token automatically.
        app.MapPost("/Account/LoginPost", async ([FromForm] LoginForm form, SignInManager<ApplicationUser> signInManager) =>
        {
            var returnUrl = ReturnUrlHelper.GetSafe(form.ReturnUrl);

            if (string.IsNullOrWhiteSpace(form.UserName) || string.IsNullOrEmpty(form.Password))
            {
                return Results.LocalRedirect(LoginUrl("invalid", returnUrl));
            }

            var result = await signInManager.PasswordSignInAsync(
                form.UserName.Trim(), form.Password, isPersistent: true, lockoutOnFailure: true);

            if (result.Succeeded)
            {
                return Results.LocalRedirect(returnUrl);
            }

            return Results.LocalRedirect(LoginUrl(result.IsLockedOut ? "locked" : "invalid", returnUrl));
        }).AllowAnonymous();

        app.MapGet("/Account/LogoutPost", async (SignInManager<ApplicationUser> signInManager) =>
        {
            await signInManager.SignOutAsync();
            return Results.LocalRedirect("/Account/Login");
        }).AllowAnonymous();

        return app;
    }

    // Only a short error CODE travels in the URL; the page maps it to text, so nothing is reflected back.
    private static string LoginUrl(string error, string returnUrl) =>
        $"/Account/Login?error={error}&returnUrl={Uri.EscapeDataString(returnUrl)}";
}
