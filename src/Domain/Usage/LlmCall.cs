using TenantRag.Domain.Common;

namespace TenantRag.Domain.Usage;

/// <summary>
/// One paid call to Claude or OpenAI, with its tokens and cost (FinOps, 07-evals-and-finops.md).
/// The tenant's monthly budget is compared with the sum of these.
/// </summary>
public sealed class LlmCall : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid? MessageId { get; private set; }

    /// <summary>The due diligence run that made this call; null for everything else.</summary>
    public Guid? RunId { get; private set; }
    public LlmPurpose Purpose { get; private set; }
    public string Model { get; private set; } = null!;
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int CacheReadTokens { get; private set; }
    public int CacheWriteTokens { get; private set; }
    public decimal CostUsd { get; private set; }
    public int LatencyMs { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>Paid with the tenant's own API key, so it does not count towards the app's daily cap.</summary>
    public bool OwnKey { get; private set; }

    private LlmCall() { } // used by EF Core

    /// <param name="messageId">The chat message this call answered; null for ingestion and evals.</param>
    public static LlmCall Create(
        Guid tenantId,
        LlmPurpose llmPurpose,
        string model,
        int inputTokens,
        int outputTokens,
        decimal costUsd,
        int latencyMs,
        DateTimeOffset now,
        Guid? messageId = null,
        int cacheReadTokens = 0,
        int cacheWriteTokens = 0,
        bool ownKey = false,
        Guid? runId = null
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        ArgumentOutOfRangeException.ThrowIfNegative(inputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(outputTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cacheReadTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(cacheWriteTokens);
        ArgumentOutOfRangeException.ThrowIfNegative(costUsd);
        ArgumentOutOfRangeException.ThrowIfNegative(latencyMs);

        return new LlmCall
        {
            TenantId = tenantId,
            MessageId = messageId,
            Purpose = llmPurpose,
            Model = model,
            InputTokens = inputTokens,
            OutputTokens = outputTokens,
            CacheReadTokens = cacheReadTokens,
            CacheWriteTokens = cacheWriteTokens,
            CostUsd = costUsd,
            LatencyMs = latencyMs,
            CreatedAt = now,
            OwnKey = ownKey,
            RunId = runId,
        };
    }
}
