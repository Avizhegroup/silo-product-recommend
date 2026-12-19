namespace Silo.ProductRecommend.Application.Exceptions;

/// <summary>The request itself is invalid (bad path, hash, dimensions ...).</summary>
public sealed class RequestValidationException(string message) : Exception(message);

/// <summary>Raised by embedding adapters. <see cref="IsTransient"/> tells the worker whether a retry makes sense.</summary>
public sealed class EmbeddingProviderException(string message, bool isTransient, Exception? inner = null)
    : Exception(message, inner)
{
    public bool IsTransient { get; } = isTransient;
}

/// <summary>An indexing step failed in a way the handler already classified.</summary>
public sealed class IndexingFailureException(string message, bool isTransient) : Exception(message)
{
    public bool IsTransient { get; } = isTransient;
}

/// <summary>The LLM answered, but not with usable, valid structured output.</summary>
public sealed class LlmOutputException(string message) : Exception(message);
