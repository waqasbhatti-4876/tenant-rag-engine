namespace TenantRag.Application.Ingestion;

/// <summary>Turns text into vectors for meaning-based search (OpenAI text-embedding-3-small).</summary>
public interface IEmbeddingService
{
    /// <summary>Stored on every chunk: changing the model means embedding everything again (ADR-002).</summary>
    string Model { get; }

    /// <summary>One request for the whole batch. The vectors come back in the same order as the texts.</summary>
    Task<EmbeddingBatch> EmbedAsync(
        IReadOnlyList<string> texts,
        CancellationToken cancellationToken
    );
}

/// <param name="Tokens">What the provider billed for this batch.</param>
/// <param name="OwnKey">Paid with the tenant's own API key.</param>
public sealed record EmbeddingBatch(
    IReadOnlyList<float[]> Vectors,
    int Tokens,
    decimal CostUsd,
    bool OwnKey = false
);
