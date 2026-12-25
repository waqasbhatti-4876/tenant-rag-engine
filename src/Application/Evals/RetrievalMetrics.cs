namespace TenantRag.Application.Evals;

/// <summary>Where a retrieved chunk is: all it takes to tell whether it is a hit (07 §3).</summary>
public readonly record struct RetrievedPassage(Guid DocumentId, int PageStart, int PageEnd);

/// <param name="Questions">The answerable questions scored.</param>
/// <param name="RecallAt5">Share of them with a hit in the top 5.</param>
/// <param name="Mrr">Mean of 1 / rank of the first hit, 0 for no hit.</param>
public sealed record RetrievalScore(int Questions, double RecallAt5, double Mrr);

/// <summary>
/// Retrieval quality without an LLM (07 §3). A chunk is a hit when it belongs to the expected
/// document and its pages overlap the expected ones: by page, not by chunk id, so the golden set
/// stays valid when documents are chunked again.
/// </summary>
public static class RetrievalMetrics
{
    public const int RecallDepth = 5;

    /// <summary>The rank of the first hit, from 1; null when nothing retrieved is a hit.</summary>
    public static int? FirstHitRank(
        IReadOnlyList<RetrievedPassage> ranked,
        Guid expectedDocumentId,
        IReadOnlyCollection<int> expectedPages
    )
    {
        for (var i = 0; i < ranked.Count; i++)
        {
            var passage = ranked[i];
            if (
                passage.DocumentId == expectedDocumentId
                && expectedPages.Any(page => page >= passage.PageStart && page <= passage.PageEnd)
            )
            {
                return i + 1;
            }
        }

        return null;
    }

    /// <summary>Recall@5 and MRR of answerable questions, one first-hit rank each (null: no hit).</summary>
    public static RetrievalScore Score(IReadOnlyCollection<int?> firstHitRanks)
    {
        if (firstHitRanks.Count == 0)
            return new RetrievalScore(0, 0, 0);

        var recall = firstHitRanks.Count(rank => rank <= RecallDepth) / (double)firstHitRanks.Count;
        var mrr = firstHitRanks.Sum(rank => rank is { } r ? 1.0 / r : 0) / firstHitRanks.Count;
        return new RetrievalScore(firstHitRanks.Count, recall, mrr);
    }
}
