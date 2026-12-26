using TenantRag.Application.Chat;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>Eval runs and their results, in the database (07 §5). The tenant comes from the scope.</summary>
public interface IEvalRuns
{
    /// <summary>A new run, waiting for the eval job. Refused when there is nothing to ask or a run is going.</summary>
    Task<EvalQueueResult> QueueAsync(EvalReranker reranker, CancellationToken cancellationToken);

    /// <summary>The tenant's latest runs, newest first.</summary>
    Task<IReadOnlyList<EvalRunView>> ListAsync(CancellationToken cancellationToken);

    /// <summary>A run's results by key; null when the tenant has no such run.</summary>
    Task<IReadOnlyList<EvalResultView>?> ListResultsAsync(
        Guid runId,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// Marks a queued run as running and returns what to ask. Null when the run is not queued: it ran
    /// already, or it was running when its process stopped (then it is marked failed, not run again:
    /// every run is paid).
    /// </summary>
    Task<EvalRunStart?> StartAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Where each chunk is; chunks deleted since are left out.</summary>
    Task<IReadOnlyDictionary<Guid, RetrievedPassage>> LocateAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken
    );

    /// <summary>One question's result and its paid calls, together.</summary>
    Task SaveResultAsync(
        Guid runId,
        GoldenQuestion question,
        EvalOutcome outcome,
        IReadOnlyList<ModelCall> calls,
        CancellationToken cancellationToken
    );

    Task FinishAsync(Guid runId, EvalScores scores, CancellationToken cancellationToken);

    /// <summary>
    /// A person's scores for one answer of a run (07 §4.3), from 1 to 5: they calibrate the judge. A second
    /// call replaces the first.
    /// </summary>
    Task<HandScoreOutcome> ScoreByHandAsync(
        Guid runId,
        string key,
        int faithfulness,
        int relevance,
        CancellationToken cancellationToken
    );
    Task FailAsync(Guid runId, string error, decimal costUsd, CancellationToken cancellationToken);
}

public enum EvalQueueOutcome
{
    Queued,
    NoGoldenQuestions,
    RunInProgress,
}

public enum HandScoreOutcome
{
    Saved,

    /// <summary>The tenant has no such run, or the run no such question.</summary>
    NotFound,

    /// <summary>The question failed with an error: there is no answer to score.</summary>
    NoAnswer,
}

/// <param name="RunId">Set when queued.</param>
public sealed record EvalQueueResult(EvalQueueOutcome Outcome, Guid? RunId = null);

public sealed record EvalRunStart(EvalReranker Reranker, IReadOnlyList<GoldenQuestion> Questions);

public sealed record EvalRunView(
    Guid Id,
    EvalRunStatus Status,
    EvalReranker Reranker,
    string PromptVersion,
    int Questions,
    int Passed,
    double? SearchRecallAt5,
    double? SearchMrr,
    double? RecallAt5,
    double? Mrr,
    string? JudgePromptVersion,
    double? Faithfulness,
    double? Relevance,
    EvalCalibration Calibration,
    decimal TotalCostUsd,
    string? Error,
    DateTimeOffset CreatedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt
);

/// <summary>How close the judge came to the scores given by hand (07 §4.3: target ±1 on 90%).</summary>
/// <param name="HandScored">Answers scored by hand.</param>
/// <param name="FaithfulnessAgreement">Share of those, also judged, where the two differ by 1 at most; null for none.</param>
public sealed record EvalCalibration(
    int HandScored,
    double? FaithfulnessAgreement,
    double? RelevanceAgreement
);

public sealed record EvalResultView(
    string Key,
    string Question,
    GoldenCategory Category,
    string? Route,
    string? Answer,
    int? SearchHitRank,
    int? HitRank,
    bool Passed,
    IReadOnlyList<string> FailedChecks,
    decimal CostUsd,
    int LatencyMs,
    string? Error,
    int? Faithfulness,
    int? Relevance,
    IReadOnlyList<string> UnsupportedClaims,
    string? JudgeReason,
    int? HumanFaithfulness,
    int? HumanRelevance
);
