using Silo.ProductRecommend.Application.Dtos;
using Silo.ProductRecommend.Application.Helpers;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Infrastructure.Llm;

/// <summary>LLM step 1. Builds the prompt, calls the agent, then validates the JSON in plain C#.</summary>
public sealed class MafRequirementsExtractor(IChatAgentRunner runner) : IRequirementsExtractor
{
    public async Task<SearchRequirements> ExtractAsync(RequirementsRequest request, CancellationToken ct)
    {
        var text = string.IsNullOrWhiteSpace(request.QueryText) ? "(no text, see the attached image)" : PromptData.Escape(request.QueryText);
        var message = $"<customer_request>\n{text}\n</customer_request>\n<explanation_language>{PromptData.Language(request.ExplanationLanguage)}</explanation_language>";

        var reply = await runner.RunAsync(
            Prompts.RequirementsAgentName, Prompts.Requirements, new AgentInput(message, request.Image, request.ImageMime), ct);

        return SearchRequirementsParser.Parse(reply);
    }
}
