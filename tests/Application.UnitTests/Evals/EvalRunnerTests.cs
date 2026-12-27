using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using TenantRag.Application.Answers;
using TenantRag.Application.Budgets;
using TenantRag.Application.Chat;
using TenantRag.Application.Evals;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.UnitTests.Evals;

public sealed class EvalRunnerTests
{
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid Report = Guid.CreateVersion7();
    private static readonly Guid Other = Guid.CreateVersion7();
    private static readonly Guid RunId = Guid.CreateVersion7();

    private readonly FakeRuns _runs = new();
    private readonly FakeLlm _llm = new();
    private readonly FakeSearch _search = new();
    private readonly FakeBudget _budget = new();
    private readonly FakeSpendCap _spendCap = new();
    private IReranker? _reranker = new ReversingReranker();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The right page of another document, the right document on other pages, and a section spanning
    // page 11: hybrid search ranks the hit third, the reranker (here: reversing) first.
    private static readonly (Guid Id, RetrievedPassage Place)[] OccupancyHits =
    [
        (Guid.CreateVersion7(), new RetrievedPassage(Other, 11, 11)),
        (Guid.CreateVersion7(), new RetrievedPassage(Report, 3, 3)),
        (Guid.CreateVersion7(), new RetrievedPassage(Report, 10, 12)),
    ];

    private static readonly GoldenQuestion Occupancy = Golden(
        "nw-001",
        "What was the occupancy rate?",
        GoldenCategory.Lookup,
        Report,
        [11],
        ["99.5"]
    );

    private static readonly GoldenQuestion Prologis = Golden(
        "nw-029",
        "What was Prologis's occupancy rate?",
        GoldenCategory.Unanswerable,
        null,
        [],
        []
    );

    [Fact]
    public async Task Each_question_is_asked_as_the_chat_would_and_the_run_is_scored()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy, Prologis]);
        _search.Hits[Occupancy.Question] = OccupancyHits;
        _llm.Answers[Occupancy.Question] = "Occupancy was 99.5% [1].";

        await RunAsync();

        var (_, occupancy, calls) = _runs.Results[0];
        Assert.Equal(("Lookup", "Occupancy was 99.5% [1]."), (occupancy.Route, occupancy.Answer));
        Assert.Equal((3, 1), (occupancy.SearchHitRank, occupancy.HitRank));
        Assert.Equal(OccupancyHits.Select(h => h.Id), occupancy.CandidateChunkIds);
        Assert.True(occupancy.Passed);
        Assert.Equal(
            [LlmPurpose.Route, LlmPurpose.EmbedQuery, LlmPurpose.Answer, LlmPurpose.Judge],
            calls.Select(c => c.Purpose)
        );
        Assert.Equal(0.0041m, occupancy.CostUsd);
        Assert.Equal(
            (5, 4, "Supported by [1]."),
            (
                occupancy.Judgement?.Faithfulness,
                occupancy.Judgement?.Relevance,
                occupancy.Judgement?.Reason
            )
        );
        Assert.Contains(
            "<answer>Occupancy was 99.5% [1].</answer>",
            Assert.Single(_llm.Judged),
            StringComparison.Ordinal
        );

        // Nothing found: the couldn't-find sentence, without paying for an answer or a judge.
        var (_, prologis, prologisCalls) = _runs.Results[1];
        Assert.Equal(AnswerPrompt.NotFound, prologis.Answer);
        Assert.True(prologis.Passed);
        Assert.Equal((null, null), (prologis.SearchHitRank, prologis.HitRank));
        Assert.Null(prologis.Judgement);
        Assert.Equal(2, prologisCalls.Count);

        // Retrieval scored on the answerable question only: rank 3, then rank 1 after reranking.
        // The judge's averages are over the one answer it judged.
        Assert.Equal(new EvalScores(2, 1, 1 / 3.0, 1, 1, 5, 4, 0.0052m), _runs.Finished);
        Assert.Null(_runs.Failed);
    }

    [Fact]
    public async Task A_judge_that_is_down_leaves_the_scores_out_and_the_run_goes_on()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy]);
        _search.Hits[Occupancy.Question] = OccupancyHits;
        _llm.Answers[Occupancy.Question] = "Occupancy was 99.5% [1].";
        _llm.JudgeDown = true;

        await RunAsync();

        var (_, occupancy, calls) = Assert.Single(_runs.Results);
        Assert.True(occupancy.Passed);
        Assert.Null(occupancy.Judgement);
        Assert.DoesNotContain(LlmPurpose.Judge, calls.Select(c => c.Purpose));
        Assert.Equal((null, null), (_runs.Finished?.Faithfulness, _runs.Finished?.Relevance));
    }

    [Fact]
    public async Task A_failed_check_or_a_failed_answer_is_recorded_and_the_run_goes_on()
    {
        var down = Golden(
            "nw-002",
            "What was NOI?",
            GoldenCategory.Lookup,
            Report,
            [12],
            ["478.7"]
        );
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy, down, Prologis]);
        _search.Hits[Occupancy.Question] = OccupancyHits;
        _search.Hits[down.Question] = OccupancyHits;
        // [9] points to no source: the saved answer drops it, the check must still see it.
        _llm.Answers[Occupancy.Question] = "Occupancy was high [1] [9].";
        _llm.Failures.Add(down.Question);

        await RunAsync();

        var occupancy = _runs.Results[0].Outcome;
        Assert.Equal(
            ["missing \"99.5\"", "a citation points to no source"],
            occupancy.FailedChecks
        );
        Assert.Equal("Occupancy was high [1].", occupancy.Answer);
        // The judge reads the answer as the user saw it, and judges it although a check failed.
        Assert.NotNull(occupancy.Judgement);
        Assert.Contains(
            "<answer>Occupancy was high [1].</answer>",
            Assert.Single(_llm.Judged),
            StringComparison.Ordinal
        );
        var failed = _runs.Results[1].Outcome;
        Assert.False(failed.Passed);
        Assert.NotNull(failed.Error);
        Assert.Empty(failed.FailedChecks);
        Assert.Null(failed.Judgement); // no answer, nothing to judge
        Assert.Equal(1, _runs.Finished!.Passed); // Prologis only
    }

    [Fact]
    public async Task A_used_up_budget_stops_the_run()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy, Prologis]);
        _budget.Status = new BudgetStatus(10m, 10m);

        await RunAsync();

        Assert.Empty(_runs.Results);
        Assert.Equal(("The monthly AI budget is used up.", 0m), _runs.Failed);
        Assert.Null(_runs.Finished);
    }

    [Fact]
    public async Task The_demos_daily_cap_stops_the_run()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy, Prologis]);
        _spendCap.Reached = true;

        await RunAsync();

        Assert.Empty(_runs.Results);
        Assert.Equal(("The demo's daily AI spending cap is reached.", 0m), _runs.Failed);
        Assert.Null(_runs.Finished);
    }

    [Fact]
    public async Task A_missing_key_stops_the_run_and_says_so()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy, Prologis]);
        _llm.KeyFailure = AiKeyException.Missing(AiProvider.Anthropic);

        await RunAsync();

        Assert.Empty(_runs.Results);
        Assert.Contains("no Claude API key", _runs.Failed?.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_run_that_is_not_queued_asks_nothing()
    {
        _runs.Start = null;

        await RunAsync();

        Assert.Empty(_llm.Asked);
        Assert.Equal((null, null), (_runs.Finished, _runs.Failed));
    }

    [Fact]
    public async Task A_reranker_that_is_switched_off_fails_the_run_before_anything_is_paid()
    {
        _runs.Start = new EvalRunStart(EvalReranker.CrossEncoder, [Occupancy]);
        _reranker = null;

        await RunAsync();

        Assert.Empty(_llm.Asked);
        Assert.Contains("switched off", _runs.Failed?.Error, StringComparison.Ordinal);
    }

    private Task RunAsync()
    {
        var runner = new EvalRunner(
            _runs,
            new FakeRerankers(_reranker),
            new AnswerJudge(_llm, NullLogger<AnswerJudge>.Instance),
            new QuestionPlanner(_llm, TimeProvider.System, NullLogger<QuestionPlanner>.Instance),
            new FakeEmbeddings(),
            _search,
            new FakeSourceLoader(),
            _llm,
            _budget,
            _spendCap,
            TimeProvider.System,
            NullLoggerFactory.Instance
        );
        return runner.RunAsync(RunId, Ct);
    }

    private static GoldenQuestion Golden(
        string key,
        string question,
        GoldenCategory category,
        Guid? document,
        int[] pages,
        string[] mustContain
    ) =>
        GoldenQuestion.Create(
            Tenant,
            key,
            new GoldenEntry(
                question,
                category,
                category == GoldenCategory.Unanswerable ? AnswerPrompt.NotFound : "An answer.",
                document,
                pages,
                mustContain,
                []
            )
        );

    private static LlmUsage Cost(decimal usd) => new("model", 100, 10, 0, 0, usd, 50);

    private sealed class FakeRuns : IEvalRuns
    {
        public EvalRunStart? Start { get; set; }
        public List<(
            GoldenQuestion Question,
            EvalOutcome Outcome,
            IReadOnlyList<ModelCall> Calls
        )> Results { get; } = [];
        public EvalScores? Finished { get; private set; }
        public (string Error, decimal CostUsd)? Failed { get; private set; }

        public Task<EvalRunStart?> StartAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult(runId == RunId ? Start : null);

        public Task<IReadOnlyDictionary<Guid, RetrievedPassage>> LocateAsync(
            IReadOnlyCollection<Guid> chunkIds,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyDictionary<Guid, RetrievedPassage>>(
                OccupancyHits
                    .Where(h => chunkIds.Contains(h.Id))
                    .ToDictionary(h => h.Id, h => h.Place)
            );

        public Task SaveResultAsync(
            Guid runId,
            GoldenQuestion question,
            EvalOutcome outcome,
            IReadOnlyList<ModelCall> calls,
            CancellationToken cancellationToken
        )
        {
            Results.Add((question, outcome, calls));
            return Task.CompletedTask;
        }

        public Task FinishAsync(Guid runId, EvalScores scores, CancellationToken cancellationToken)
        {
            Finished = scores;
            return Task.CompletedTask;
        }

        public Task<HandScoreOutcome> ScoreByHandAsync(
            Guid runId,
            string key,
            int faithfulness,
            int relevance,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task FailAsync(
            Guid runId,
            string error,
            decimal costUsd,
            CancellationToken cancellationToken
        )
        {
            Failed = (error, costUsd);
            return Task.CompletedTask;
        }

        public Task<EvalQueueResult> QueueAsync(
            EvalReranker reranker,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();

        public Task<IReadOnlyList<EvalRunView>> ListAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<EvalResultView>?> ListResultsAsync(
            Guid runId,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException();
    }

    private sealed class FakeRerankers(IReranker? reranker) : IEvalRerankers
    {
        public IReranker? Get(EvalReranker choice) => reranker;
    }

    /// <summary>Puts the last candidate first, so the reranked order differs from the searched one.</summary>
    private sealed class ReversingReranker : IReranker
    {
        public Task<IReadOnlyList<double>> ScoreAsync(
            string query,
            IReadOnlyList<string> passages,
            CancellationToken cancellationToken
        ) => Task.FromResult<IReadOnlyList<double>>([.. passages.Select((_, i) => (double)i)]);
    }

    /// <summary>
    /// The plan keeps the question as typed; the answer depends on the question; the judge gives 5 and 4.
    /// </summary>
    private sealed class FakeLlm : ILlmClient
    {
        public Dictionary<string, string> Answers { get; } = [];
        public HashSet<string> Failures { get; } = [];
        public List<string> Asked { get; } = [];
        public List<string> Judged { get; } = [];
        public bool JudgeDown { get; set; }
        public AiKeyException? KeyFailure { get; set; }

        public Task<LlmResult<T>> CompleteJsonAsync<T>(
            string systemPrompt,
            string userMessage,
            CancellationToken cancellationToken
        )
            where T : class, new()
        {
            if (typeof(T) == typeof(JudgeAnswer))
            {
                if (JudgeDown)
                    throw new LlmUnavailableException("down", new HttpRequestException());

                Judged.Add(userMessage);
                var verdict = new JudgeAnswer
                {
                    Reason = "Supported by [1].",
                    Faithfulness = 5,
                    Relevance = 4,
                };
                return Task.FromResult(new LlmResult<T>((T)(object)verdict, Cost(0.001m)));
            }
            if (KeyFailure is not null)
                throw KeyFailure;

            Asked.Add(userMessage);
            var plan = new RouteAnswer { Route = QuestionRoute.Lookup, StandaloneQuery = "" };
            return Task.FromResult(new LlmResult<T>((T)(object)plan, Cost(0.001m)));
        }

        public async IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
            string systemPrompt,
            string userMessage,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            await Task.Yield();
            var question = Answers
                .Keys.Concat(Failures)
                .First(q => userMessage.Contains(q, StringComparison.Ordinal));
            if (Failures.Contains(question))
                throw new LlmUnavailableException("down", new HttpRequestException());

            yield return new LlmText(Answers[question]);
            yield return new LlmFinished(Cost(0.002m), true, 900);
        }
    }

    private sealed class FakeSearch : IHybridSearch
    {
        public Dictionary<string, (Guid Id, RetrievedPassage Place)[]> Hits { get; } = [];

        public Task<IReadOnlyList<SearchHit>> SearchAsync(
            string queryText,
            float[] queryVector,
            int limit,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<SearchHit>>(
                Hits.TryGetValue(queryText, out var hits)
                    ?
                    [
                        .. hits.Select(
                            (h, i) => new SearchHit(h.Id, 1.0 / (i + 1), i + 1, null, "text")
                        ),
                    ]
                    : []
            );
    }

    /// <summary>One source per chunk, so citations [1] to [n] are valid.</summary>
    private sealed class FakeSourceLoader : ISourceLoader
    {
        public Task<IReadOnlyList<Source>> LoadAsync(
            IReadOnlyList<Guid> childIdsBestFirst,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult<IReadOnlyList<Source>>([
                .. childIdsBestFirst.Select(
                    (id, i) =>
                        new Source(
                            i + 1,
                            Report,
                            "report.pdf",
                            1,
                            1,
                            "text",
                            [new SourceMatch(id, [])]
                        )
                ),
            ]);
    }

    private sealed class FakeEmbeddings : IEmbeddingService
    {
        public string Model => "test-embedding";

        public Task<EmbeddingBatch> EmbedAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                new EmbeddingBatch([.. texts.Select(_ => new float[] { 1, 0 })], 5, 0.0001m)
            );
    }

    private sealed class FakeBudget : ITenantBudget
    {
        public BudgetStatus Status { get; set; } = new(0.50m, 10m);

        public Task<BudgetStatus> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Status);
    }

    private sealed class FakeSpendCap : ISpendCap
    {
        public bool Reached { get; set; }

        public Task<bool> IsReachedAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Reached);
    }
}
