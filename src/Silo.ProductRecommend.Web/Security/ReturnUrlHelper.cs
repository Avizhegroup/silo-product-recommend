namespace Silo.ProductRecommend.Web.Security;

/// <summary>Open-redirect protection: only local, app-relative URLs are accepted after login.</summary>
public static class ReturnUrlHelper
{
    public static bool IsSafe(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2000 || url.Any(char.IsControl))
        {
            return false;
        }

        // "/path" is local; "//host", "/\host", "http://x", "javascript:x" are not.
        return url[0] == '/' && (url.Length == 1 || (url[1] != '/' && url[1] != '\\'));
    }

    public static string GetSafe(string? url, string fallback = "/") => IsSafe(url) ? url! : fallback;
}
