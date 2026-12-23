using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using TenantRag.Application.Answers;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Llm;
using TenantRag.Application.Retrieval;

namespace TenantRag.Application.Questions;

/// <summary>
/// Answers one question, start to end (04 §1): plan → embed → search → rerank → sources → streamed answer.
/// Plain C#, no agent framework: the flow is fixed (04 §9). The tenant comes from the scope, as everywhere.
/// </summary>
public sealed class AskQuestionHandler(
    QuestionPlanner planner,
    IEmbeddingService embeddings,
    IHybridSearch search,
    IReranker reranker,
    ISourceLoader sourceLoader,
    ILlmClient llm,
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

    public const string TelemetrySourceName = "TenantRag.Questions";
    private static readonly ActivitySource Telemetry = new(TelemetrySourceName);

    /// <summary>
    /// The events of one answer. Stop the enumeration (or cancel the token) and the work stops too,
    /// including the Claude call, so no more tokens are billed.
    /// </summary>
    public async IAsyncEnumerable<AskEvent> AskAsync(
        string? question,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        question = question?.Trim();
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
        var work = RunAsync(question, events.Writer, stop.Token);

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
        string question,
        ChannelWriter<AskEvent> events,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await AnswerAsync(question, events, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Stop: nobody is listening any more.
        }
        catch (LlmUnavailableException ex)
        {
            logger.LogWarning(ex, "Claude is not available, the answer stopped.");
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
            events.TryComplete();
        }
    }

    private async Task AnswerAsync(
        string question,
        ChannelWriter<AskEvent> events,
        CancellationToken cancellationToken
    )
    {
        // Ids and counts only, never the question or the answer (08 T9).
        using var activity = Telemetry.StartActivity("ask");
        var started = Stopwatch.GetTimestamp();
        var firstToken = true;
        var cost = 0m;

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

            events.TryWrite(item); // unfounded: always succeeds
        }

        void Finish(QuestionRoute route, int sources)
        {
            activity?.SetTag("ask.sources", sources);
            activity?.SetTag("ask.cost_usd", (double)cost);
            logger.LogInformation(
                "Answered a {Route} question with {Sources} sources for ${Cost}",
                route,
                sources,
                cost
            );
            Send(new AskDone(cost, route));
        }

        // 1. Rewrite + route (Haiku). Falls back to the question as typed by itself.
        Send(new AskStep(AskStep.Rewriting));
        var (plan, planUsage) = await planner.PlanAsync(question, [], cancellationToken);
        cost += planUsage?.CostUsd ?? 0m;
        activity?.SetTag("ask.route", plan.Route.ToString());

        if (plan.Route == QuestionRoute.Chat)
        {
            Send(new AskToken(ChatReply));
            Finish(plan.Route, 0);
            return;
        }

        // 2. Hybrid search, once per query.
        Send(new AskStep(AskStep.Searching));
        var (candidates, embedCost) = await SearchAsync(plan.Searches, cancellationToken);
        cost += embedCost;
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

        if (sources.Count == 0)
        {
            // Nothing to read: say so without paying for an answer.
            Send(new AskToken(AnswerPrompt.NotFound));
            Finish(plan.Route, 0);
            return;
        }

        // 5-6. The answer (Sonnet), streamed; each source is sent the first time it is cited.
        Send(new AskStep(AskStep.Answering));
        var citations = new CitationTracker(sources.Count);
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
                case LlmText text:
                    Send(new AskToken(text.Text));
                    foreach (var n in citations.Add(text.Text))
                        Send(new AskCitation(Citation.From(sources[n - 1])));
                    break;

                case LlmFinished finished:
                    cost += finished.Usage.CostUsd;
                    if (!finished.Complete)
                        logger.LogWarning("The answer was cut off or declined by the model");
                    break;
            }
        }

        Finish(plan.Route, sources.Count);
    }

    /// <summary>
    /// One embedding request for all queries, then one search per query. The searches run one after
    /// another: they share this request's database connection, and each takes only tens of milliseconds.
    /// </summary>
    private async Task<(IReadOnlyList<SearchHit> Hits, decimal Cost)> SearchAsync(
        IReadOnlyList<string> queries,
        CancellationToken cancellationToken
    )
    {
        var vectors = await embeddings.EmbedAsync(queries, cancellationToken);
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

        return (hits, vectors.CostUsd);
    }
}
