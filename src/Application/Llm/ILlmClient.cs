namespace TenantRag.Application.Llm;

/// <summary>Calls a large language model. The implementation (Claude) lives in Infrastructure.</summary>
public interface ILlmClient
{
    /// <summary>
    /// One question, one answer in the shape of <typeparamref name="T"/> (the JSON schema is built from the class),
    /// from the small, fast model. For routing and judging, not for answers the user reads.
    /// </summary>
    /// <exception cref="LlmUnavailableException">The provider is down, overloaded or rejected the request.</exception>
    Task<LlmResult<T>> CompleteJsonAsync<T>(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken
    )
        where T : class, new();
}

/// <param name="Value">Null when the model declined, or was cut off before the JSON was complete.</param>
/// <param name="Usage">Billed in every case, so it is always here.</param>
public sealed record LlmResult<T>(T? Value, LlmUsage Usage)
    where T : class;

/// <summary>What one call used and cost. Becomes one llm_calls row (07 §6).</summary>
public sealed record LlmUsage(
    string Model,
    int InputTokens,
    int OutputTokens,
    int CacheReadTokens,
    int CacheWriteTokens,
    decimal CostUsd,
    int LatencyMs
);

public sealed class LlmUnavailableException(string message, Exception inner)
    : Exception(message, inner);
