using TenantRag.Domain.Common;

namespace TenantRag.Domain.Evals;

/// <summary>
/// One golden question of a run: what retrieval found, what the answer said, and which checks failed.
/// Keeps the key and question as they were, so it still reads after the golden file changes.
/// </summary>
public sealed class EvalResult : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }

    /// <summary>Null once the question is taken out of the golden set.</summary>
    public Guid? GoldenQuestionId { get; private set; }

    public string Key { get; private set; } = null!;
    public string Question { get; private set; } = null!;
    public GoldenCategory Category { get; private set; }

    /// <summary>The route the planner chose ("Lookup", "Compare", "Chat"); null when the question failed first.</summary>
    public string? Route { get; private set; }

    /// <summary>The answer as the user would have seen it; null when the question failed.</summary>
    public string? Answer { get; private set; }

    /// <summary>Hybrid search's candidates, best first (07 §3: the first measuring point).</summary>
    public IReadOnlyList<Guid> CandidateChunkIds { get; private set; } = [];

    /// <summary>What the reranker kept, best first: these became the sources.</summary>
    public IReadOnlyList<Guid> BestChunkIds { get; private set; } = [];

    /// <summary>Rank (from 1) of the first correct chunk among the candidates; null for none or unanswerable.</summary>
    public int? SearchHitRank { get; private set; }

    /// <summary>The same among the reranked chunks.</summary>
    public int? HitRank { get; private set; }

    /// <summary>One sentence per failed deterministic check (07 §4.1), such as <c>missing "26,720"</c>.</summary>
    public IReadOnlyList<string> FailedChecks { get; private set; } = [];

    public bool Passed { get; private set; }
    public decimal CostUsd { get; private set; }
    public int LatencyMs { get; private set; }

    /// <summary>Why no answer came: the answer service was down, for example. Safe to show.</summary>
    public string? Error { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private EvalResult() { } // used by EF Core

    public static EvalResult Record(
        Guid runId,
        GoldenQuestion question,
        EvalOutcome outcome,
        DateTimeOffset now
    )
    {
        ArgumentNullException.ThrowIfNull(question);
        ArgumentNullException.ThrowIfNull(outcome);
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));

        return new EvalResult
        {
            TenantId = question.TenantId,
            RunId = runId,
            GoldenQuestionId = question.Id,
            Key = question.Key,
            Question = question.Question,
            Category = question.Category,
            Route = outcome.Route,
            Answer = outcome.Answer,
            CandidateChunkIds = [.. outcome.CandidateChunkIds],
            BestChunkIds = [.. outcome.BestChunkIds],
            SearchHitRank = outcome.SearchHitRank,
            HitRank = outcome.HitRank,
            FailedChecks = [.. outcome.FailedChecks],
            Passed = outcome.Passed,
            CostUsd = outcome.CostUsd,
            LatencyMs = outcome.LatencyMs,
            Error = outcome.Error,
            CreatedAt = now,
        };
    }
}

/// <summary>What asking one golden question produced.</summary>
public sealed record EvalOutcome(
    string? Route,
    string? Answer,
    IReadOnlyList<Guid> CandidateChunkIds,
    IReadOnlyList<Guid> BestChunkIds,
    int? SearchHitRank,
    int? HitRank,
    IReadOnlyList<string> FailedChecks,
    decimal CostUsd,
    int LatencyMs,
    string? Error
)
{
    /// <summary>An answer came, and every check passed.</summary>
    public bool Passed => Error is null && FailedChecks.Count == 0;
}
