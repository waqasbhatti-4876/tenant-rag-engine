using System.Text;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Answers;
using TenantRag.Application.Budgets;
using TenantRag.Application.Chat;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.Evals;

/// <summary>
/// Runs a golden set (07 §5): each question goes through the chat's own <see cref="AskQuestionHandler"/>,
/// so the run measures exactly what users get. Then retrieval is scored by page (07 §3), and the answer
/// by the deterministic checks (07 §4.1) and the judge (07 §4.2). Nothing is saved as a chat; the paid
/// calls are saved as costs.
/// </summary>
public sealed class EvalRunner(
    IEvalRuns runs,
    IEvalRerankers rerankers,
    AnswerJudge judge,
    QuestionPlanner planner,
    IEmbeddingService embeddings,
    IHybridSearch search,
    ISourceLoader sourceLoader,
    ILlmClient llm,
    ITenantBudget budget,
    ISpendCap spendCap,
    TimeProvider timeProvider,
    ILoggerFactory loggerFactory
)
{
    private readonly ILogger _logger = loggerFactory.CreateLogger<EvalRunner>();

    public async Task RunAsync(Guid runId, CancellationToken cancellationToken)
    {
        var start = await runs.StartAsync(runId, cancellationToken);
        if (start is null)
        {
            _logger.LogWarning("Eval run {RunId} is not queued, so it does not run", runId);
            return;
        }

        var cost = 0m;
        try
        {
            var reranker = rerankers.Get(start.Reranker);
            if (reranker is null)
            {
                await runs.FailAsync(
                    runId,
                    $"The {start.Reranker} reranker is switched off here (Reranker:Mode).",
                    cost,
                    cancellationToken
                );
                return;
            }

            var passed = 0;
            var afterSearch = new List<int?>();
            var afterRerank = new List<int?>();
            var faithfulness = new List<int>();
            var relevance = new List<int>();
            foreach (var question in start.Questions)
            {
                var asked = await AskAsync(question, reranker, cancellationToken);
                cost += asked.Outcome.CostUsd;
                if (asked.StopReason is { } reason)
                {
                    await runs.FailAsync(runId, reason, cost, cancellationToken);
                    return;
                }

                await runs.SaveResultAsync(
                    runId,
                    question,
                    asked.Outcome,
                    asked.Calls,
                    cancellationToken
                );
                if (asked.Outcome.Passed)
                    passed++;

                // Retrieval is scored on the answerable questions only: the others have no right page.
                if (question.ExpectedDocumentId is not null)
                {
                    afterSearch.Add(asked.Outcome.SearchHitRank);
                    afterRerank.Add(asked.Outcome.HitRank);
                }

                if (asked.Outcome.Judgement is { } judged)
                {
                    faithfulness.Add(judged.Faithfulness);
                    relevance.Add(judged.Relevance);
                }
            }

            var search = RetrievalMetrics.Score(afterSearch);
            var reranked = RetrievalMetrics.Score(afterRerank);
            await runs.FinishAsync(
                runId,
                new EvalScores(
                    passed,
                    search.RecallAt5,
                    search.Mrr,
                    reranked.RecallAt5,
                    reranked.Mrr,
                    Average(faithfulness),
                    Average(relevance),
                    cost
                ),
                cancellationToken
            );
            _logger.LogInformation(
                "Eval run {RunId} finished: {Passed} of {Questions} passed, recall@5 {Recall:0.00}, faithfulness {Faithfulness:0.00}, ${Cost}",
                runId,
                passed,
                start.Questions.Count,
                reranked.RecallAt5,
                Average(faithfulness),
                cost
            );
        }
        catch (Exception ex)
        {
            var stopped =
                ex is OperationCanceledException && cancellationToken.IsCancellationRequested;
            _logger.LogError(ex, "Eval run {RunId} failed", runId);
            // Not the job's token: the process may be stopping, and the run must still say so.
            await runs.FailAsync(
                runId,
                stopped
                    ? "Stopped: the Api shut down during the run."
                    : "The run failed: see the Api log.",
                cost,
                CancellationToken.None
            );
        }
    }

    private async Task<Asked> AskAsync(
        GoldenQuestion question,
        IReranker reranker,
        CancellationToken cancellationToken
    )
    {
        var store = new CapturingChatStore();
        var handler = new AskQuestionHandler(
            planner,
            embeddings,
            search,
            reranker,
            sourceLoader,
            llm,
            store,
            budget,
            spendCap,
            timeProvider,
            loggerFactory.CreateLogger<AskQuestionHandler>()
        );

        var started = timeProvider.GetTimestamp();
        var streamed = new StringBuilder();
        AskRetrieved? retrieved = null;
        AskError? error = null;
        var input = new AskInput(
            Guid.Empty, // no user: nothing is saved as a chat
            null,
            Guid.CreateVersion7(),
            question.Question,
            ReportRetrieval: true
        );
        await foreach (var item in handler.AskAsync(input, cancellationToken))
        {
            switch (item)
            {
                case AskToken token:
                    streamed.Append(token.Text);
                    break;
                case AskRetrieved found:
                    retrieved = found;
                    break;
                case AskError failed:
                    error = failed;
                    break;
            }
        }
        // The answer's time, as the user would wait for it; the judge comes after.
        var latencyMs = (int)timeProvider.GetElapsedTime(started).TotalMilliseconds;
        List<ModelCall> calls = [.. store.Saved?.Calls ?? []];
        var sources = retrieved?.Sources ?? [];
        var answer = store.Saved?.Answer?.Text;
        JudgeVerdict? verdict = null;
        // Without sources there is nothing to judge against: the reply is the fixed couldn't-find sentence.
        if (error is null && answer is not null && sources.Count > 0)
        {
            var (judged, usage) = await judge.JudgeAsync(
                question.Question,
                sources,
                answer,
                cancellationToken
            );
            verdict = judged;
            if (usage is not null)
                calls.Add(new ModelCall(LlmPurpose.Judge, usage));
        }
        var candidates = retrieved?.CandidateIds ?? [];
        var best = retrieved?.BestIds ?? [];
        int? searchRank = null,
            rank = null;
        if (question.ExpectedDocumentId is { } documentId)
        {
            var places = await runs.LocateAsync([.. candidates.Union(best)], cancellationToken);
            List<RetrievedPassage> Place(IReadOnlyList<Guid> ids) =>
                [.. ids.Select(id => places.GetValueOrDefault(id))]; // deleted: no document, never a hit
            searchRank = RetrievalMetrics.FirstHitRank(
                Place(candidates),
                documentId,
                question.ExpectedPages
            );
            rank = RetrievalMetrics.FirstHitRank(Place(best), documentId, question.ExpectedPages);
        }

        var outcome = new EvalOutcome(
            store.Saved?.Answer?.Route.ToString(),
            answer,
            candidates,
            best,
            searchRank,
            rank,
            error is null
                ? AnswerChecks.FindFailures(question, streamed.ToString(), sources.Count)
                : [],
            calls.Sum(c => c.Usage.CostUsd),
            latencyMs,
            error?.Message,
            verdict
        );
        var stopReason = error?.Code switch
        {
            AskError.BudgetExceeded => "The monthly AI budget is used up.",
            AskError.DemoPaused => "The demo's daily AI spending cap is reached.",
            AskError.ApiKey => error.Message,
            _ => null,
        };
        return new Asked(outcome, calls, stopReason);
    }

    private static double? Average(List<int> scores) => scores.Count == 0 ? null : scores.Average();

    /// <param name="StopReason">Why no further question can be answered either: the run fails with it.</param>
    private sealed record Asked(
        EvalOutcome Outcome,
        IReadOnlyList<ModelCall> Calls,
        string? StopReason
    );

    /// <summary>Takes what the handler would save as a chat, and keeps it here instead.</summary>
    private sealed class CapturingChatStore : IChatStore
    {
        public ChatExchange? Saved { get; private set; }

        public Task<IReadOnlyList<ChatTurn>?> LoadHistoryAsync(
            Guid sessionId,
            Guid userId,
            int maxMessages,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<ChatTurn>?>(null); // never called: no session

        public Task SaveAsync(ChatExchange exchange, CancellationToken cancellationToken)
        {
            Saved = exchange;
            return Task.CompletedTask;
        }
    }
}
