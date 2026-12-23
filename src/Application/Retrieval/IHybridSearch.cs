namespace TenantRag.Application.Retrieval;

/// <summary>
/// Finds the current tenant's child chunks that best match a question, by meaning (vector)
/// and by keywords (full-text), merged with Reciprocal Rank Fusion (04 §3, ADR-002).
/// </summary>
public interface IHybridSearch
{
    /// <param name="queryText">The question as text, for the keyword search.</param>
    /// <param name="queryVector">The same question embedded with the ingestion model.</param>
    /// <param name="limit">How many candidates to return (the reranker gets 30).</param>
    Task<IReadOnlyList<SearchHit>> SearchAsync(
        string queryText,
        float[] queryVector,
        int limit,
        CancellationToken cancellationToken
    );
}

/// <summary>One candidate chunk. A rank is null when that search did not find the chunk.</summary>
/// <param name="Content">The chunk's text, for the reranker.</param>
public sealed record SearchHit(
    Guid ChunkId,
    double Score,
    int? VectorRank,
    int? TextRank,
    string Content
);
