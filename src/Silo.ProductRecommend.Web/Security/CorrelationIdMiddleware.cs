using System.Diagnostics;

namespace Silo.ProductRecommend.Web.Security;

/// <summary>
/// Gives every request a correlation id (taken from <c>X-Correlation-Id</c> when it is a safe token, otherwise generated),
/// echoes it in the response and puts it in the logging scope, so one request can be followed across logs.
/// </summary>
public sealed class CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";

    public async Task InvokeAsync(HttpContext context)
    {
        var id = context.Request.Headers[HeaderName].FirstOrDefault();
        if (!IsSafe(id)) id = Activity.Current?.TraceId.ToString() ?? Guid.NewGuid().ToString("N");

        context.Response.Headers[HeaderName] = id;
        context.Items[HeaderName] = id;

        using (logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id! }))
        {
            await next(context);
        }
    }

    /// <summary>Header values are echoed back, so only short alphanumeric tokens are accepted (no header injection).</summary>
    public static bool IsSafe(string? value) =>
        !string.IsNullOrEmpty(value) && value.Length <= 64 && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}
