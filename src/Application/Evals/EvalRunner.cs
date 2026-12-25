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

namespace TenantRag.Application.Evals;

/// <summary>
/// Runs a golden set (07 §5): each question goes through the chat's own <see cref="AskQuestionHandler"/>,
/// so the run measures exactly what users get. Then retrieval is scored by page (07 §3) and the answer
/// by the deterministic checks (07 §4.1). Nothing is saved as a chat; the paid calls are saved as costs.
/// </summary>
public sealed class EvalRunner(
    IEvalRuns runs,
    IEvalRerankers rerankers,
    QuestionPlanner planner,
    IEmbeddingService embeddings,
    IHybridSearch search,
    ISourceLoader sourceLoader,
    ILlmClient llm,
    ITenantBudget budget,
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
            foreach (var question in start.Questions)
            {
                var asked = await AskAsync(question, reranker, cancellationToken);
                cost += asked.Outcome.CostUsd;
                if (asked.BudgetUsedUp)
                {
                    await runs.FailAsync(
                        runId,
                        "The monthly AI budget is used up.",
                        cost,
                        cancellationToken
                    );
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
                    cost
                ),
                cancellationToken
            );
            _logger.LogInformation(
                "Eval run {RunId} finished: {Passed} of {Questions} passed, recall@5 {Recall:0.00}, ${Cost}",
                runId,
                passed,
                start.Questions.Count,
                reranked.RecallAt5,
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

        var calls = store.Saved?.Calls ?? [];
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
            store.Saved?.Answer?.Text,
            candidates,
            best,
            searchRank,
            rank,
            error is null
                ? AnswerChecks.FindFailures(
                    question,
                    streamed.ToString(),
                    retrieved?.SourceCount ?? 0
                )
                : [],
            calls.Sum(c => c.Usage.CostUsd),
            (int)timeProvider.GetElapsedTime(started).TotalMilliseconds,
            error?.Message
        );
        return new Asked(outcome, calls, error?.Code == AskError.BudgetExceeded);
    }

    private sealed record Asked(
        EvalOutcome Outcome,
        IReadOnlyList<ModelCall> Calls,
        bool BudgetUsedUp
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
