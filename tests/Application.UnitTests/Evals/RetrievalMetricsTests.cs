using TenantRag.Application.Evals;

namespace TenantRag.Application.UnitTests.Evals;

public sealed class RetrievalMetricsTests
{
    private static readonly Guid Report = Guid.CreateVersion7();
    private static readonly Guid Other = Guid.CreateVersion7();

    [Fact]
    public void A_hit_is_the_expected_document_on_an_expected_page()
    {
        RetrievedPassage[] ranked =
        [
            new(Other, 12, 12), // the right page of another document
            new(Report, 3, 4), // the right document, other pages
            new(Report, 11, 13), // spans page 12
            new(Report, 12, 12),
        ];

        Assert.Equal(3, RetrievalMetrics.FirstHitRank(ranked, Report, [12]));
        Assert.Equal(2, RetrievalMetrics.FirstHitRank(ranked, Report, [4, 40]));
        Assert.Null(RetrievalMetrics.FirstHitRank(ranked, Report, [20]));
        Assert.Null(RetrievalMetrics.FirstHitRank([], Report, [12]));
    }

    [Fact]
    public void Recall_counts_hits_in_the_top_5_and_mrr_rewards_hits_near_the_top()
    {
        // Ranks 1, 3 and 6, and one question without a hit.
        var score = RetrievalMetrics.Score([1, 3, null, 6]);

        Assert.Equal(4, score.Questions);
        Assert.Equal(0.5, score.RecallAt5); // ranks 1 and 3; 6 is too far down
        Assert.Equal((1 + 1 / 3.0 + 0 + 1 / 6.0) / 4, score.Mrr, precision: 10);
    }

    [Fact]
    public void Rank_5_still_counts_for_recall()
    {
        Assert.Equal(1, RetrievalMetrics.Score([5]).RecallAt5);
    }

    [Fact]
    public void No_questions_score_zero()
    {
        Assert.Equal(new RetrievalScore(0, 0, 0), RetrievalMetrics.Score([]));
    }
}
