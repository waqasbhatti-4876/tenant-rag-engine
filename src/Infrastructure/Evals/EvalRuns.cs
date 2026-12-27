using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Answers;
using TenantRag.Application.Chat;
using TenantRag.Application.Evals;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Evals;

/// <summary>Eval runs in Postgres. The tenant filter and RLS apply to every query (ADR-001).</summary>
public sealed class EvalRuns(
    AppDbContext db,
    ITenantContext tenantContext,
    TimeProvider timeProvider
) : IEvalRuns
{
    public const int ListSize = 50;

    public async Task<EvalQueueResult> QueueAsync(
        EvalReranker reranker,
        CancellationToken cancellationToken
    )
    {
        var tenantId = TenantId();
        if (!await db.GoldenQuestions.AnyAsync(cancellationToken))
            return new EvalQueueResult(EvalQueueOutcome.NoGoldenQuestions);

        // One run at a time: two would pay twice for the same numbers. A run older than this died.
        var now = timeProvider.GetUtcNow();
        var since = now - EvalRun.StaleAfter;
        var going = await db.EvalRuns.AnyAsync(
            r =>
                (r.Status == EvalRunStatus.Queued || r.Status == EvalRunStatus.Running)
                && r.CreatedAt > since,
            cancellationToken
        );
        if (going)
            return new EvalQueueResult(EvalQueueOutcome.RunInProgress);

        var run = EvalRun.Queue(
            tenantId,
            reranker,
            AnswerPrompt.Version,
            AnswerJudge.PromptVersion,
            now
        );
        db.EvalRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        return new EvalQueueResult(EvalQueueOutcome.Queued, run.Id);
    }

    public async Task<IReadOnlyList<EvalRunView>> ListAsync(CancellationToken cancellationToken)
    {
        // The counts are subqueries of the one query. "Agreed": both scores there, at most 1 apart
        // (a missing score makes the difference null, and null is never <= 1).
        var rows = await db
            .EvalRuns.AsNoTracking()
            .OrderByDescending(r => r.CreatedAt)
            .Take(ListSize)
            .Select(r => new
            {
                Run = r,
                HandScored = db.EvalResults.Count(e =>
                    e.RunId == r.Id && e.HumanFaithfulness != null
                ),
                FaithfulnessCompared = db.EvalResults.Count(e =>
                    e.RunId == r.Id && e.HumanFaithfulness != null && e.Faithfulness != null
                ),
                FaithfulnessAgreed = db.EvalResults.Count(e =>
                    e.RunId == r.Id
                    && e.HumanFaithfulness - e.Faithfulness <= 1
                    && e.Faithfulness - e.HumanFaithfulness <= 1
                ),
                RelevanceCompared = db.EvalResults.Count(e =>
                    e.RunId == r.Id && e.HumanRelevance != null && e.Relevance != null
                ),
                RelevanceAgreed = db.EvalResults.Count(e =>
                    e.RunId == r.Id
                    && e.HumanRelevance - e.Relevance <= 1
                    && e.Relevance - e.HumanRelevance <= 1
                ),
            })
            .ToListAsync(cancellationToken);

        return
        [
            .. rows.Select(x => new EvalRunView(
                x.Run.Id,
                x.Run.Status,
                x.Run.Reranker,
                x.Run.PromptVersion,
                x.Run.Questions,
                x.Run.Passed,
                x.Run.SearchRecallAt5,
                x.Run.SearchMrr,
                x.Run.RecallAt5,
                x.Run.Mrr,
                x.Run.JudgePromptVersion,
                x.Run.Faithfulness,
                x.Run.Relevance,
                new EvalCalibration(
                    x.HandScored,
                    Share(x.FaithfulnessAgreed, x.FaithfulnessCompared),
                    Share(x.RelevanceAgreed, x.RelevanceCompared)
                ),
                x.Run.TotalCostUsd,
                x.Run.Error,
                x.Run.CreatedAt,
                x.Run.StartedAt,
                x.Run.FinishedAt
            )),
        ];
    }

    public async Task<IReadOnlyList<EvalResultView>?> ListResultsAsync(
        Guid runId,
        CancellationToken cancellationToken
    )
    {
        if (!await db.EvalRuns.AnyAsync(r => r.Id == runId, cancellationToken))
            return null;

        return await db
            .EvalResults.AsNoTracking()
            .Where(r => r.RunId == runId)
            .OrderBy(r => r.Key)
            .Select(r => new EvalResultView(
                r.Key,
                r.Question,
                r.Category,
                r.Route,
                r.Answer,
                r.SearchHitRank,
                r.HitRank,
                r.Passed,
                r.FailedChecks,
                r.CostUsd,
                r.LatencyMs,
                r.Error,
                r.Faithfulness,
                r.Relevance,
                r.UnsupportedClaims,
                r.JudgeReason,
                r.HumanFaithfulness,
                r.HumanRelevance
            ))
            .ToListAsync(cancellationToken);
    }

    public async Task<EvalRunStart?> StartAsync(Guid runId, CancellationToken cancellationToken)
    {
        var run = await db.EvalRuns.FirstOrDefaultAsync(r => r.Id == runId, cancellationToken);
        if (run is null)
            return null;

        if (run.Status == EvalRunStatus.Running)
        {
            // Its process stopped during the run, and Hangfire started the job again.
            run.Fail("Stopped: the Api shut down during the run.", run.TotalCostUsd, Now());
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }

        if (run.Status != EvalRunStatus.Queued)
            return null;

        var questions = await db
            .GoldenQuestions.AsNoTracking()
            .OrderBy(q => q.Key)
            .ToListAsync(cancellationToken);
        run.Start(questions.Count, Now());
        await db.SaveChangesAsync(cancellationToken);
        return new EvalRunStart(run.Reranker, questions);
    }

    public async Task<IReadOnlyDictionary<Guid, RetrievedPassage>> LocateAsync(
        IReadOnlyCollection<Guid> chunkIds,
        CancellationToken cancellationToken
    )
    {
        if (chunkIds.Count == 0)
            return new Dictionary<Guid, RetrievedPassage>();

        var ids = chunkIds.ToList();
        return await db
            .Chunks.AsNoTracking()
            .Where(c => ids.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.DocumentId,
                c.PageStart,
                c.PageEnd,
            })
            .ToDictionaryAsync(
                c => c.Id,
                c => new RetrievedPassage(c.DocumentId, c.PageStart, c.PageEnd),
                cancellationToken
            );
    }

    public async Task SaveResultAsync(
        Guid runId,
        GoldenQuestion question,
        EvalOutcome outcome,
        IReadOnlyList<ModelCall> calls,
        CancellationToken cancellationToken
    )
    {
        var now = Now();
        db.EvalResults.Add(EvalResult.Record(runId, question, outcome, now));

        // What the question cost counts towards the tenant's budget, as any other AI call (07 §6).
        foreach (var call in calls)
        {
            db.LlmCalls.Add(
                LlmCall.Create(
                    question.TenantId,
                    call.Purpose,
                    call.Usage.Model,
                    call.Usage.InputTokens,
                    call.Usage.OutputTokens,
                    call.Usage.CostUsd,
                    call.Usage.LatencyMs,
                    now,
                    messageId: null,
                    call.Usage.CacheReadTokens,
                    call.Usage.CacheWriteTokens,
                    call.Usage.OwnKey
                )
            );
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task FinishAsync(
        Guid runId,
        EvalScores scores,
        CancellationToken cancellationToken
    )
    {
        var run = await db.EvalRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        run.Finish(scores, Now());
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<HandScoreOutcome> ScoreByHandAsync(
        Guid runId,
        string key,
        int faithfulness,
        int relevance,
        CancellationToken cancellationToken
    )
    {
        var result = await db.EvalResults.FirstOrDefaultAsync(
            r => r.RunId == runId && r.Key == key,
            cancellationToken
        );
        if (result is null)
            return HandScoreOutcome.NotFound;
        if (result.Answer is null)
            return HandScoreOutcome.NoAnswer;

        result.ScoreByHand(faithfulness, relevance);
        await db.SaveChangesAsync(cancellationToken);
        return HandScoreOutcome.Saved;
    }

    public async Task FailAsync(
        Guid runId,
        string error,
        decimal costUsd,
        CancellationToken cancellationToken
    )
    {
        var run = await db.EvalRuns.FirstAsync(r => r.Id == runId, cancellationToken);
        run.Fail(error, costUsd, Now());
        await db.SaveChangesAsync(cancellationToken);
    }

    private Guid TenantId() =>
        tenantContext.TenantId
        ?? throw new InvalidOperationException("An eval run belongs to a tenant.");

    private DateTimeOffset Now() => timeProvider.GetUtcNow();

    private static double? Share(int part, int whole) => whole == 0 ? null : (double)part / whole;
}
