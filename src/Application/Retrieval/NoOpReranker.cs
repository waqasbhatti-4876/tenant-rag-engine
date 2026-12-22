using TenantRag.Application.Retrieval;

namespace TenantRag.Application.Retrieval;

/// <summary>
/// Keeps hybrid search's order (first passage = highest score). Used when reranking is switched off,
/// for the A/B test on the golden set (ADR-003), and as the fallback when the reranker is down.
/// </summary>
public sealed class NoOpReranker : IReranker
{
    public Task<IReadOnlyList<double>> ScoreAsync(
        string query,
        IReadOnlyList<string> passages,
        CancellationToken cancellationToken
    )
    {
        IReadOnlyList<double> scores = passages.Select((_, index) => -(double)index).ToList();
        return Task.FromResult(scores);
    }
}
