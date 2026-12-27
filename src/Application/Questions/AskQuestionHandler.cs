using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Answers;
using TenantRag.Application.Budgets;
using TenantRag.Application.Chat;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.Questions;

/// <summary>
/// Answers one question, start to end (04 §1): budget → history → plan → embed → search → rerank →
/// sources → streamed answer → save. Plain C#, no agent framework: the flow is fixed (04 §9).
/// The tenant comes from the scope, as everywhere.
/// </summary>
public sealed class AskQuestionHandler(
    QuestionPlanner planner,
    IEmbeddingService embeddings,
    IHybridSearch search,
    IReranker reranker,
    ISourceLoader sourceLoader,
    ILlmClient llm,
    IChatStore chats,
    ITenantBudget budget,
    ISpendCap spendCap,
    TimeProvider timeProvider,
    ILogger<AskQuestionHandler> logger
)
{
    public const int MaxQuestionLength = 2_000;

    /// <summary>Hybrid search candidates for the reranker, shared between the sub-queries of a comparison.</summary>
    public const int Candidates = 30;

    /// <summary>The reranker keeps these children; they become at most this many sources (04 §4).</summary>
    public const int BestChildren = 6;

    /// <summary>The reply to greetings and "what can you do?" (route chat): no search, no cost.</summary>
    public const string ChatReply =
        "Hi! Ask me anything about your documents. Every answer comes with its sources, so you can check it.";

    /// <summary>The model declined or wrote nothing: say so, instead of an empty answer.</summary>
    public const string NoAnswer =
        "I can't answer this question. Please try asking it another way.";

    public const string BudgetUsedUp =
        "Your team's monthly AI budget is used up. Contact your admin.";

    public const string DemoPaused =
        "The demo has used up today's AI budget. Come back tomorrow: it starts again at midnight UTC.";

    public const string TelemetrySourceName = "TenantRag.Questions";
    private static readonly ActivitySource Telemetry = new(TelemetrySourceName);

    /// <summary>
    /// The events of one answer. Stop the enumeration (or cancel the token) and the work stops too,
    /// including the Claude call, so no more tokens are billed.
    /// </summary>
    public async IAsyncEnumerable<AskEvent> AskAsync(
        AskInput input,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var question = input.Text?.Trim();
        if (string.IsNullOrEmpty(question) || question.Length > MaxQuestionLength)
        {
            yield return new AskError(
                AskError.InvalidRequest,
                $"Ask a question of 1 to {MaxQuestionLength} characters."
            );
            yield break;
        }

        // The pipeline writes events into a channel and this method passes them on. That keeps the
        // pipeline a normal async method with one try/catch (C# cannot yield inside a try with a catch).
        var events = Channel.CreateUnbounded<AskEvent>(
            new UnboundedChannelOptions { SingleReader = true, SingleWriter = true }
        );
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var run = new Run(input, question, timeProvider.GetUtcNow());
        var work = RunAsync(run, events.Writer, stop.Token);

        try
        {
            await foreach (var item in events.Reader.ReadAllAsync(cancellationToken))
            {
                yield return item;
            }
        }
        finally
        {
            // The reader left early (Stop, or the connection dropped): stop the work and wait for it,
            // so nothing uses this request's database connection after the request ends.
            await stop.CancelAsync();
            await work;
        }
    }

    /// <summary>Never throws: a failure becomes an <see cref="AskError"/> event.</summary>
    private async Task RunAsync(
        Run run,
        ChannelWriter<AskEvent> events,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await AnswerAsync(run, events, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stop: nobody is listening any more.
        }
        catch (AiKeyException ex)
        {
            logger.LogWarning(ex, "No usable API key, the answer stopped");
            events.TryWrite(new AskError(AskError.ApiKey, ex.Message));
        }
        catch (LlmUnavailableException ex)
        {
            logger.LogWarning(ex, "Claude is not available, the answer stopped");
            events.TryWrite(
                new AskError(
                    AskError.Internal,
                    "The answer service is not available right now. Please try again in a minute."
                )
            );
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Answering a question failed");
            events.TryWrite(
                new AskError(AskError.Internal, "Something went wrong. Please try again.")
            );
        }
        finally
        {
            if (!run.Saved)
                await SaveCostsOnlyAsync(run);
            events.TryComplete();
        }
    }

    private async Task AnswerAsync(
        Run run,
        ChannelWriter<AskEvent> events,
        CancellationToken cancellationToken
    )
    {
        // Ids and counts only, never the question or the answer (08 T9).
        using var activity = Telemetry.StartActivity("ask");
        var started = Stopwatch.GetTimestamp();
        var firstToken = true;

        void Send(AskEvent item)
        {
            if (item is AskToken && firstToken)
            {
                firstToken = false;
                activity?.SetTag(
                    "ask.first_token_ms",
                    (int)Stopwatch.GetElapsedTime(started).TotalMilliseconds
                );
            }

            events.TryWrite(item); // unbounded: always succeeds
        }

        // Saved before "done", so the browser can rely on the answer being there (04 §6).
        async Task FinishAsync(
            QuestionPlan plan,
            string text,
            string? promptVersion,
            IReadOnlyList<Source> cited,
            int sources
        )
        {
            var answer = new ChatAnswer(
                run.Input.MessageId,
                text,
                plan.StandaloneQuery,
                plan.Route,
                promptVersion,
                cited,
                timeProvider.GetUtcNow()
            );
            await chats.SaveAsync(run.ToExchange(answer), cancellationToken);
            run.Saved = true;

            var cost = run.Cost;
            activity?.SetTag("ask.sources", sources);
            activity?.SetTag("ask.cited", cited.Count);
            activity?.SetTag("ask.cost_usd", (double)cost);
            logger.LogInformation(
                "Answered a {Route} question with {Sources} sources ({Cited} cited) for ${Cost}",
                plan.Route,
                sources,
                cited.Count,
                cost
            );
            Send(new AskDone(run.SessionId, cost, plan.Route));
        }

        // First the demo's daily cap over all tenants, the kill switch (07 §7), before anything is paid.
        if (await spendCap.IsReachedAsync(cancellationToken))
        {
            logger.LogWarning(
                "The demo's daily spending cap is reached: the question was refused."
            );
            Send(new AskError(AskError.DemoPaused, DemoPaused));
            run.Saved = true; // nothing to save
            return;
        }

        // Then the tenant's monthly budget (07 §7). Questions already running may still finish, so
        // the budget (and the cap) can be passed by a few cents.
        var spending = await budget.GetAsync(cancellationToken);
        var usedPercent = (int)(spending.UsedShare * 100);
        activity?.SetTag("ask.budget_used_percent", usedPercent);
        if (spending.IsUsedUp)
        {
            logger.LogWarning("The monthly budget is used up: the question was refused.");
            Send(new AskError(AskError.BudgetExceeded, BudgetUsedUp));
            run.Saved = true; // nothing to save
            return;
        }

        if (spending.IsNearlyUsedUp)
            logger.LogWarning("{Percent}% of the monthly budget is used", usedPercent);

        // 0. A follow-up: the last messages of the chat help the rewrite ("and in 2023?").
        IReadOnlyList<ChatTurn> history = [];
        if (run.Input.SessionId is { } sessionId)
        {
            var earlier = await chats.LoadHistoryAsync(
                sessionId,
                run.Input.UserId,
                QuestionPlanner.MaxTurns,
                cancellationToken
            );
            if (earlier is null)
            {
                // Unknown, deleted or someone else's: the same answer for all three.
                Send(new AskError(AskError.InvalidRequest, "This chat does not exist."));
                run.Saved = true; // nothing to save
                return;
            }

            history = earlier;
        }

        // 1. Rewrite + route (Haiku). Falls back to the question as typed by itself.
        Send(new AskStep(AskStep.Rewriting));
        var (plan, planUsage) = await planner.PlanAsync(run.Question, history, cancellationToken);
        if (planUsage is not null)
            run.Calls.Add(new ModelCall(LlmPurpose.Route, planUsage)); // one call rewrites and routes
        activity?.SetTag("ask.route", plan.Route.ToString());
        activity?.SetTag("ask.history", history.Count);

        if (plan.Route == QuestionRoute.Chat)
        {
            Send(new AskToken(ChatReply));
            await FinishAsync(plan, ChatReply, null, [], 0);
            return;
        }

        // 2. Hybrid search, once per query.
        Send(new AskStep(AskStep.Searching));
        var candidates = await SearchAsync(run, plan.Searches, cancellationToken);
        activity?.SetTag("ask.candidates", candidates.Count);

        // 3-4. Rerank, then the parents of the best children become the numbered sources.
        Send(new AskStep(AskStep.Reranking));
        var best = await reranker.PickBestAsync(
            plan.StandaloneQuery,
            candidates,
            hit => hit.Content,
            BestChildren,
            cancellationToken
        );
        var sources = await sourceLoader.LoadAsync(
            [.. best.Select(hit => hit.ChunkId)],
            cancellationToken
        );

        if (run.Input.ReportRetrieval)
        {
            Send(
                new AskRetrieved(
                    [.. candidates.Select(hit => hit.ChunkId)],
                    [.. best.Select(hit => hit.ChunkId)],
                    sources
                )
            );
        }

        if (sources.Count == 0)
        {
            // Nothing to read: say so without paying for an answer.
            Send(new AskToken(AnswerPrompt.NotFound));
            await FinishAsync(plan, AnswerPrompt.NotFound, null, [], 0);
            return;
        }

        // 5-6. The answer (Sonnet), streamed; each source is sent the first time it is cited.
        Send(new AskStep(AskStep.Answering));
        var citations = new CitationTracker(sources.Count);
        var cited = new List<Source>();
        var text = new StringBuilder();
        await foreach (
            var item in llm.StreamAnswerAsync(
                AnswerPrompt.System,
                AnswerPrompt.UserMessage(sources, plan.StandaloneQuery),
                cancellationToken
            )
        )
        {
            switch (item)
            {
                case LlmText piece:
                    text.Append(piece.Text);
                    Send(new AskToken(piece.Text));
                    foreach (var n in citations.Add(piece.Text))
                    {
                        cited.Add(sources[n - 1]);
                        Send(new AskCitation(Citation.From(sources[n - 1])));
                    }
                    break;

                case LlmFinished finished:
                    run.Calls.Add(new ModelCall(LlmPurpose.Answer, finished.Usage));
                    if (!finished.Complete)
                        logger.LogWarning("The answer was cut off or declined by the model");
                    break;
            }
        }

        // 6. Check the citations of the whole answer (04 §6).
        var (answer, removed) = CitationTracker.RemoveInvalidMarkers(
            text.ToString(),
            sources.Count
        );
        if (removed > 0)
        {
            logger.LogWarning("Removed {Count} citations that point to no source", removed);
            activity?.SetTag("ask.invalid_citations", removed);
        }

        if (answer.Length == 0)
        {
            Send(new AskToken(NoAnswer));
            answer = NoAnswer;
        }
        else if (
            cited.Count == 0
            && !answer.StartsWith(AnswerPrompt.NotFound, StringComparison.Ordinal)
        )
        {
            // An answer without a single source cannot be checked: the judge looks at these first (Week 4).
            logger.LogWarning("The answer cites no source");
            activity?.SetTag("ask.uncited", true);
        }

        await FinishAsync(plan, answer, AnswerPrompt.Version, cited, sources.Count);
    }

    /// <summary>
    /// One embedding request for all queries, then one search per query. The searches run one after
    /// another: they share this request's database connection, and each takes only tens of milliseconds.
    /// </summary>
    private async Task<IReadOnlyList<SearchHit>> SearchAsync(
        Run run,
        IReadOnlyList<string> queries,
        CancellationToken cancellationToken
    )
    {
        var started = timeProvider.GetTimestamp();
        var vectors = await embeddings.EmbedAsync(queries, cancellationToken);
        run.Calls.Add(
            new ModelCall(
                LlmPurpose.EmbedQuery,
                new LlmUsage(
                    embeddings.Model,
                    vectors.Tokens,
                    0,
                    0,
                    0,
                    vectors.CostUsd,
                    (int)timeProvider.GetElapsedTime(started).TotalMilliseconds,
                    vectors.OwnKey
                )
            )
        );

        var perQuery = Candidates / queries.Count; // 30, or 15 / 10 per side of a comparison
        var hits = new List<SearchHit>();
        var seen = new HashSet<Guid>();
        for (var i = 0; i < queries.Count; i++)
        {
            var found = await search.SearchAsync(
                queries[i],
                vectors.Vectors[i],
                perQuery,
                cancellationToken
            );

            foreach (var hit in found)
            {
                // A chunk found by two sub-queries is one candidate.
                if (seen.Add(hit.ChunkId))
                    hits.Add(hit);
            }
        }

        return hits;
    }

    /// <summary>
    /// Stopped or failed: the calls that finished were billed, so they still count towards the
    /// tenant's budget. Never throws, and runs even after Stop (the request is still open).
    /// </summary>
    private async Task SaveCostsOnlyAsync(Run run)
    {
        if (run.Calls.Count == 0)
            return;

        try
        {
            await chats.SaveAsync(run.ToExchange(answer: null), CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Saving the cost of an unfinished answer failed");
        }
    }

    /// <summary>What one question has produced so far.</summary>
    private sealed class Run(AskInput input, string question, DateTimeOffset askedAt)
    {
        public AskInput Input { get; } = input;
        public string Question { get; } = question;

        /// <summary>A new chat gets its id now, so "done" can tell the browser.</summary>
        public Guid SessionId { get; } = input.SessionId ?? Guid.CreateVersion7();

        public List<ModelCall> Calls { get; } = [];
        public bool Saved { get; set; }
        public decimal Cost => Calls.Sum(c => c.Usage.CostUsd);

        public ChatExchange ToExchange(ChatAnswer? answer) =>
            new(
                SessionId,
                Input.SessionId is null,
                Input.UserId,
                Question,
                askedAt,
                answer,
                Calls,
                Input.ClientMessageId
            );
    }
}
