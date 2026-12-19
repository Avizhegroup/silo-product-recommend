using System.Collections.Concurrent;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using OpenAI;
using Silo.ProductRecommend.Infrastructure.Embeddings;
using Silo.ProductRecommend.Infrastructure.Options;

namespace Silo.ProductRecommend.Infrastructure.Llm;

/// <summary>
/// Microsoft Agent Framework agents on top of the OpenAI SDK chat client, pointed at the same router.
/// One agent per name is created once and reused; each call is a fresh, stateless turn (no shared session), so
/// concurrent requests cannot see each other's data.
/// </summary>
public sealed class MafChatAgentRunner(OpenAIClient client, LlmOptions options, LlmGate gate) : IChatAgentRunner
{
    private readonly ConcurrentDictionary<string, AIAgent> _agents = new(StringComparer.Ordinal);

    public Task<string> RunAsync(string agentName, string instructions, AgentInput input, CancellationToken ct)
    {
        var agent = _agents.GetOrAdd(agentName, name =>
            client.GetChatClient(options.Model).AsIChatClient().AsAIAgent(instructions: instructions, name: name));

        var contents = new List<AIContent> { new TextContent(input.Text) };
        if (input.Image is { Length: > 0 })
        {
            contents.Add(new DataContent(input.Image, input.ImageMime ?? "image/jpeg"));
        }

        var messages = new List<ChatMessage> { new(ChatRole.User, contents) };

        return gate.RunAsync(async () =>
        {
            var response = await agent.RunAsync(messages, cancellationToken: ct);
            return response.Text;
        }, ct);
    }
}
