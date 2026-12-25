namespace TenantRag.Domain.Evals;

/// <summary>Which reranker an eval run uses: the A/B test of ADR-003.</summary>
public enum EvalReranker
{
    /// <summary>The cross-encoder in the parser service, as in the chat.</summary>
    CrossEncoder,

    /// <summary>No reranking: hybrid search's order.</summary>
    None,
}
