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

    /// <summary>
    /// The answer the user reads, from the large model, as it is written. The last item is always
    /// <see cref="LlmFinished"/>, with the cost.
    /// </summary>
    /// <exception cref="LlmUnavailableException">The provider is down, overloaded or the stream broke.</exception>
    IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken
    );
}

public abstract record LlmStreamItem;

/// <summary>The next piece of the answer, a few words long.</summary>
public sealed record LlmText(string Text) : LlmStreamItem;

/// <param name="Complete">False when the model declined or ran out of tokens: the text may be cut off.</param>
/// <param name="FirstTextMs">Time to the first word, what the user feels (04 §8: target &lt; 1 s for this step).</param>
public sealed record LlmFinished(LlmUsage Usage, bool Complete, int FirstTextMs) : LlmStreamItem;

/// <param name="Value">Null when the model declined, or was cut off before the JSON was complete.</param>
/// <param name="Usage">Billed in every case, so it is always here.</param>
public sealed record LlmResult<T>(T? Value, LlmUsage Usage)
    where T : class;

/// <summary>What one call used and cost. Becomes one llm_calls row (07 §6).</summary>
/// <param name="OwnKey">Paid with the tenant's own API key.</param>
public sealed record LlmUsage(
    string Model,
    int InputTokens,
    int OutputTokens,
    int CacheReadTokens,
    int CacheWriteTokens,
    decimal CostUsd,
    int LatencyMs,
    bool OwnKey = false
);

public sealed class LlmUnavailableException(string message, Exception inner)
    : Exception(message, inner);
