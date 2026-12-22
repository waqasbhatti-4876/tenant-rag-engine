namespace TenantRag.Infrastructure.Retrieval;

public sealed class RerankerOptions
{
    public const string SectionName = "Reranker";

    /// <summary>Which reranker to use (ADR-003); "None" keeps hybrid search's order (A/B tests).</summary>
    public RerankerMode Mode { get; set; } = RerankerMode.CrossEncoder;

    /// <summary>
    /// A user is waiting for the answer (04 §8 budgets 700 ms for reranking). After this,
    /// the question goes on without reranking instead of failing.
    /// </summary>
    public int TimeoutSeconds { get; set; } = 3;
}

public enum RerankerMode
{
    /// <summary>The cross-encoder in the parser service (POST /rerank).</summary>
    CrossEncoder,

    /// <summary>No reranking.</summary>
    None,
}
