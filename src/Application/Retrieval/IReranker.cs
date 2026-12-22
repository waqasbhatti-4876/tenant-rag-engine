namespace TenantRag.Application.Retrieval;

/// <summary>
/// Re-scores search candidates by reading the question and each passage together (ADR-003).
/// Much more precise than hybrid search's scores, but too slow to run on every chunk,
/// so it only sees the ~30 candidates hybrid search found.
/// </summary>
public interface IReranker
{
    /// <returns>One score per passage, in the same order. Higher means a better answer to the query.</returns>
    Task<IReadOnlyList<double>> ScoreAsync(
        string query,
        IReadOnlyList<string> passages,
        CancellationToken cancellationToken
    );
}
