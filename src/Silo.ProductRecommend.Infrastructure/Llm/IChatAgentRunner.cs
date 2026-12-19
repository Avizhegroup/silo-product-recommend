namespace Silo.ProductRecommend.Infrastructure.Llm;

/// <summary>Plain input for an agent turn. Deliberately free of SDK types so callers and tests stay independent of MAF.</summary>
public sealed record AgentInput(string Text, byte[]? Image = null, string? ImageMime = null);

/// <summary>
/// Runs ONE stateless turn of a named agent and returns its text. The only implementation that touches Microsoft
/// Agent Framework is <see cref="MafChatAgentRunner"/>; everything above it is plain C#.
/// </summary>
public interface IChatAgentRunner
{
    Task<string> RunAsync(string agentName, string instructions, AgentInput input, CancellationToken ct);
}
