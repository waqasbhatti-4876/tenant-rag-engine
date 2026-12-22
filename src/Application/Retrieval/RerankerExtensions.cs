namespace TenantRag.Application.Retrieval;

public static class RerankerExtensions
{
    /// <summary>
    /// Scores the candidates and keeps the best <paramref name="count"/>, best first
    /// (04 §4: top 30 → top 6). Equal scores keep the order they came in (hybrid search's order).
    /// </summary>
    public static async Task<IReadOnlyList<T>> PickBestAsync<T>(
        this IReranker reranker,
        string query,
        IReadOnlyList<T> candidates,
        Func<T, string> textOf,
        int count,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(count);
        if (candidates.Count == 0)
            return [];

        var scores = await reranker.ScoreAsync(
            query,
            candidates.Select(textOf).ToList(),
            cancellationToken
        );
        if (scores.Count != candidates.Count)
            throw new InvalidOperationException(
                $"The reranker returned {scores.Count} scores for {candidates.Count} passages."
            );

        // OrderByDescending is stable: ties keep their original order.
        return candidates
            .Select((candidate, index) => (candidate, score: scores[index]))
            .OrderByDescending(x => x.score)
            .Take(count)
            .Select(x => x.candidate)
            .ToList();
    }
}
