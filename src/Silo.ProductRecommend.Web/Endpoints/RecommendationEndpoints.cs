using System.Security.Claims;
using Silo.ProductRecommend.Application;
using Silo.ProductRecommend.Application.Abstractions;
using Silo.ProductRecommend.Application.Features.Indexing.Commands;
using Silo.ProductRecommend.Application.Features.Indexing.Queries;
using Silo.ProductRecommend.Application.Features.Recommendations;
using Silo.ProductRecommend.Domain.Enums;
using Silo.ProductRecommend.Web.Security;

namespace Silo.ProductRecommend.Web.Endpoints;

public static class RecommendationEndpoints
{
    public static IEndpointRouteBuilder MapRecommendationEndpoints(this IEndpointRouteBuilder app)
    {
        // Customer endpoints: any signed-in user.
        var api = app.MapGroup("/api").RequireAuthorization(AppPolicies.SignedIn);

        api.MapPost("/product-recommendations/search", async (
                HttpRequest request, ClaimsPrincipal user, IDispatcher dispatcher, RecommendationSettings settings, CancellationToken ct) =>
            {
                var command = await RecommendationRequestBinder.BindAsync(request, UserName(user), settings, ct);
                return Results.Ok(await dispatcher.SendAsync(command, ct));
            })
            .RequireRateLimiting(AppPolicies.SearchRateLimit);

        api.MapGet("/product-recommendations/{recommendationId}", async (
            string recommendationId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken ct) =>
        {
            var result = await dispatcher.QueryAsync(
                new GetRecommendationQuery(recommendationId, UserName(user), user.IsInRole(AppRoles.Administrator)), ct);
            return result is null ? Results.NotFound() : Results.Ok(result);
        });

        // Images are never served from a public folder: they go through authorization and the product/image check.
        api.MapGet("/products/{productId:long}/images/{imageId:guid}", async (
            long productId, Guid imageId, HttpContext http, IDispatcher dispatcher, CancellationToken ct) =>
        {
            var file = await dispatcher.QueryAsync(new GetProductImageQuery(productId, imageId), ct);
            if (file is null) return Results.NotFound();

            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.CacheControl = "private, max-age=3600";
            return Results.Stream(file.Content, file.MimeType);
        });

        // Administrative endpoints: Administrator role only.
        var admin = app.MapGroup("/api/admin").RequireAuthorization(AppPolicies.AdminOnly);

        admin.MapPost("/products/{productId:long}/reindex", async (
            long productId, ClaimsPrincipal user, IDispatcher dispatcher, CancellationToken ct) =>
        {
            var enqueued = await dispatcher.SendAsync(new ReindexProductCommand(productId, UserName(user)), ct);
            return Results.Accepted(value: new { productId, enqueued });
        });

        admin.MapGet("/products/{productId:long}/indexing-status", async (
            long productId, IDispatcher dispatcher, CancellationToken ct) =>
            Results.Ok(await dispatcher.QueryAsync(new GetProductIndexingStatusQuery(productId), ct)));

        return app;
    }

    private static string UserName(ClaimsPrincipal user) => user.Identity?.Name ?? "unknown";
}
