using System.Text.Json;
using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Infrastructure.Llm;

/// <summary>LLM step 2. Sends catalogue facts for a small shortlist; ids and fields returned are validated against it.</summary>
public sealed class MafCandidateReranker(IChatAgentRunner runner) : ICandidateReranker
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = false };

    public async Task<RerankResult> RerankAsync(RerankRequest request, CancellationToken ct)
    {
        var candidates = request.Candidates.Select(c => new
        {
            productId = c.ProductId,
            title = PromptData.Escape(c.Title, 300),
            brand = c.Brand is null ? null : PromptData.Escape(c.Brand, 100),
            category = c.Category is null ? null : PromptData.Escape(c.Category, 200),
            price = c.Price,
            currency = c.Currency,
            inStock = c.InStock,
            description = c.Description is null ? null : PromptData.Escape(c.Description, 400),
            attributes = c.Attributes.Take(20).ToDictionary(a => PromptData.Escape(a.Key, 60), a => PromptData.Escape(a.Value, 120))
        });

        var requirements = request.Requirements is null ? "{}" : JsonSerializer.Serialize(request.Requirements, Json);
        var query = string.IsNullOrWhiteSpace(request.QueryText) ? "(no text, see the attached image)" : PromptData.Escape(request.QueryText);

        var message =
            $"<customer_request>\n{query}\n</customer_request>\n" +
            $"<requirements>\n{PromptData.Escape(requirements, 4000)}\n</requirements>\n" +
            $"<explanation_language>{PromptData.Language(request.ExplanationLanguage)}</explanation_language>\n" +
            $"<candidates>\n{PromptData.Escape(JsonSerializer.Serialize(candidates, Json), 60000)}\n</candidates>";

        var reply = await runner.RunAsync(
            Prompts.RerankAgentName, Prompts.Rerank, new AgentInput(message, request.Image, request.ImageMime), ct);

        return RerankResultParser.Parse(reply, request.Candidates.Select(c => c.ProductId).ToHashSet());
    }
}
