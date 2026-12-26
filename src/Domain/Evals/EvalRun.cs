using TenantRag.Domain.Common;

namespace TenantRag.Domain.Evals;

/// <summary>
/// One pass over the tenant's golden set with one configuration (07 §5): every question asked as the
/// chat would ask it, then scored. Paid: each question costs about one chat answer.
/// </summary>
public sealed class EvalRun : Entity, ITenantOwned
{
    /// <summary>A run takes minutes. One still queued or running after this has died with its process.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);

    public Guid TenantId { get; private set; }
    public EvalRunStatus Status { get; private set; }
    public EvalReranker Reranker { get; private set; }

    /// <summary>The answer prompt the run used, so runs before and after a prompt change can be compared.</summary>
    public string PromptVersion { get; private set; } = null!;

    public int Questions { get; private set; }

    /// <summary>Questions whose answer passed every deterministic check (07 §4.1).</summary>
    public int Passed { get; private set; }

    /// <summary>Recall@5 and MRR of the answerable questions after hybrid search (top 30)...</summary>
    public double? SearchRecallAt5 { get; private set; }
    public double? SearchMrr { get; private set; }

    /// <summary>...and after reranking (top 6): the difference is what the reranker adds (07 §3).</summary>
    public double? RecallAt5 { get; private set; }
    public double? Mrr { get; private set; }

    /// <summary>The judge prompt the run used (07 §4.2); null for runs from before the judge.</summary>
    public string? JudgePromptVersion { get; private set; }

    /// <summary>The judge's average scores (1-5) over the answers it judged; null when it judged none.</summary>
    public double? Faithfulness { get; private set; }
    public double? Relevance { get; private set; }

    public decimal TotalCostUsd { get; private set; }
    public string? Error { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    private EvalRun() { } // used by EF Core

    public static EvalRun Queue(
        Guid tenantId,
        EvalReranker reranker,
        string promptVersion,
        string judgePromptVersion,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(promptVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(judgePromptVersion);
        return new EvalRun
        {
            TenantId = tenantId,
            Status = EvalRunStatus.Queued,
            Reranker = reranker,
            PromptVersion = promptVersion,
            JudgePromptVersion = judgePromptVersion,
            CreatedAt = now,
        };
    }

    public void Start(int questions, DateTimeOffset now)
    {
        if (Status != EvalRunStatus.Queued)
            throw new DomainException($"Only a queued run can start; this one is {Status}.");
        ArgumentOutOfRangeException.ThrowIfNegative(questions);

        Status = EvalRunStatus.Running;
        Questions = questions;
        StartedAt = now;
    }

    public void Finish(EvalScores scores, DateTimeOffset now)
    {
        if (Status != EvalRunStatus.Running)
            throw new DomainException($"Only a running run can finish; this one is {Status}.");
        ArgumentNullException.ThrowIfNull(scores);

        Status = EvalRunStatus.Finished;
        Passed = scores.Passed;
        SearchRecallAt5 = scores.SearchRecallAt5;
        SearchMrr = scores.SearchMrr;
        RecallAt5 = scores.RecallAt5;
        Mrr = scores.Mrr;
        Faithfulness = scores.Faithfulness;
        Relevance = scores.Relevance;
        TotalCostUsd = scores.CostUsd;
        FinishedAt = now;
    }

    /// <param name="costUsd">What the questions asked so far cost: they were paid for.</param>
    public void Fail(string error, decimal costUsd, DateTimeOffset now)
    {
        if (Status is EvalRunStatus.Finished or EvalRunStatus.Failed)
            throw new DomainException($"The run is already {Status}.");
        ArgumentException.ThrowIfNullOrWhiteSpace(error);

        Status = EvalRunStatus.Failed;
        Error = error;
        TotalCostUsd = costUsd;
        FinishedAt = now;
    }
}

/// <summary>What a finished run measured.</summary>
/// <param name="Faithfulness">The judge's average; null when it judged no answer.</param>
public sealed record EvalScores(
    int Passed,
    double SearchRecallAt5,
    double SearchMrr,
    double RecallAt5,
    double Mrr,
    double? Faithfulness,
    double? Relevance,
    decimal CostUsd
);
