using System.ClientModel;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Silo.ProductRecommend.Application.Exceptions;

namespace Silo.ProductRecommend.Web.Endpoints;

/// <summary>
/// Maps exceptions of <c>/api</c> calls to RFC 7807 problem responses. Clients get a stable, safe message; the exception
/// itself (with details) is logged with the request's correlation id and never serialised to the client.
/// </summary>
public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        if (!context.Request.Path.StartsWithSegments("/api")) return false;
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested) return true;

        var (status, title, detail) = Map(exception);
        if (status >= 500) logger.LogError(exception, "API request failed with {Status}.", status);

        context.Response.StatusCode = status;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = status,
            Title = title,
            Detail = detail,
            Extensions = { ["correlationId"] = context.Items[Security.CorrelationIdMiddleware.HeaderName] }
        }, ct);
        return true;
    }

    public static (int Status, string Title, string? Detail) Map(Exception exception) => exception switch
    {
        RequestValidationException e => (StatusCodes.Status400BadRequest, "Invalid request", e.Message),
        EmbeddingProviderException { IsTransient: true } => (StatusCodes.Status503ServiceUnavailable, "AI service temporarily unavailable", "Please retry shortly."),
        EmbeddingProviderException or IndexingFailureException or ClientResultException =>
            (StatusCodes.Status502BadGateway, "AI service error", "The AI service returned an unusable response."),
        BadHttpRequestException => (StatusCodes.Status400BadRequest, "Invalid request", "The request could not be read."),
        _ => (StatusCodes.Status500InternalServerError, "Unexpected error", null)
    };
}
