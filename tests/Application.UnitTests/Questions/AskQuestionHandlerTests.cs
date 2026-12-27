using System.Runtime.CompilerServices;
using Microsoft.Extensions.Logging.Abstractions;
using TenantRag.Application.Answers;
using TenantRag.Application.Budgets;
using TenantRag.Application.Chat;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.UnitTests.Questions;

public sealed class AskQuestionHandlerTests
{
    private static readonly Guid Report = Guid.CreateVersion7();
    private static readonly Guid User = Guid.CreateVersion7();

    private readonly FakeLlm _llm = new();
    private readonly FakeEmbeddings _embeddings = new();
    private readonly FakeSearch _search = new();
    private readonly FakeSourceLoader _sources = new();
    private readonly FakeChatStore _chats = new();
    private readonly FakeBudget _budget = new();
    private readonly FakeSpendCap _spendCap = new();
    private readonly Guid _messageId = Guid.CreateVersion7();

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_lookup_streams_the_steps_the_answer_its_citation_and_the_cost()
    {
        _llm.Answer = ["Revenue was $5.2m ", "[1", "]."];

        var events = await AskAsync("What was revenue?");

        Assert.Equal(
            [
                new AskStep(AskStep.Rewriting),
                new AskStep(AskStep.Searching),
                new AskStep(AskStep.Reranking),
                new AskStep(AskStep.Answering),
                new AskToken("Revenue was $5.2m "),
                new AskToken("[1"),
                new AskToken("]."),
            ],
            events[..7]
        );
        var citation = Assert.IsType<AskCitation>(events[7]).Citation;
        Assert.Equal(
            (1, Report, "report.pdf", 4),
            (citation.N, citation.DocumentId, citation.FileName, citation.Page)
        );
        // Plan 0.001 + query embedding 0.0001 + answer 0.002, in a new chat.
        var done = Assert.IsType<AskDone>(events[8]);
        Assert.Equal((0.0031m, QuestionRoute.Lookup), (done.CostUsd, done.Route));
        Assert.Equal(_chats.Saved.Single().SessionId, done.SessionId);
        Assert.Equal(9, events.Count);
    }

    [Fact]
    public async Task The_browser_id_of_the_question_is_saved_with_the_answer()
    {
        _llm.Answer = ["Revenue was $5.2m [1]."];
        var clientMessageId = Guid.CreateVersion7();

        await AskAsync("What was revenue?", clientMessageId: clientMessageId);

        Assert.Equal(clientMessageId, Assert.Single(_chats.Saved).ClientMessageId);
    }

    [Fact]
    public async Task The_question_the_answer_its_citations_and_every_paid_call_are_saved()
    {
        _llm.Answer = ["Revenue was $5.2m [1]."];

        await AskAsync("What was revenue?");

        var saved = Assert.Single(_chats.Saved);
        Assert.True(saved.IsNewSession);
        Assert.Equal((User, "What was revenue?"), (saved.UserId, saved.Question));
        var answer = saved.Answer!;
        Assert.Equal(_messageId, answer.MessageId);
        Assert.Equal("Revenue was $5.2m [1].", answer.Text);
        Assert.Equal(AnswerPrompt.Version, answer.PromptVersion);
        Assert.Equal([1], answer.CitedSources.Select(s => s.Number));
        Assert.Equal(
            [
                (LlmPurpose.Route, 0.001m),
                (LlmPurpose.EmbedQuery, 0.0001m),
                (LlmPurpose.Answer, 0.002m),
            ],
            saved.Calls.Select(c => (c.Purpose, c.Usage.CostUsd))
        );
        Assert.Equal(
            ("test-embedding", 5),
            (saved.Calls[1].Usage.Model, saved.Calls[1].Usage.InputTokens)
        );
    }

    [Fact]
    public async Task A_follow_up_sends_the_chat_so_far_to_the_rewrite()
    {
        var chat = Guid.CreateVersion7();
        _chats.Histories[chat] =
        [
            new ChatTurn(true, "What was Northwind's revenue in 2024?"),
            new ChatTurn(false, "It was $5.2m [1]."),
        ];

        var events = await AskAsync("and in 2023?", chat);

        Assert.Contains(
            "User: What was Northwind's revenue in 2024?\nAssistant: It was $5.2m [1].",
            _llm.PlanUserMessage,
            StringComparison.Ordinal
        );
        var saved = Assert.Single(_chats.Saved);
        Assert.Equal((chat, false), (saved.SessionId, saved.IsNewSession));
        Assert.Equal(chat, Assert.IsType<AskDone>(events[^1]).SessionId);
    }

    [Fact]
    public async Task A_chat_that_is_not_the_users_is_refused_before_anything_is_paid()
    {
        var events = await AskAsync("and in 2023?", Guid.CreateVersion7());

        var error = Assert.IsType<AskError>(Assert.Single(events));
        Assert.Equal(AskError.InvalidRequest, error.Code);
        Assert.Null(_llm.PlanUserMessage);
        Assert.Empty(_chats.Saved);
    }

    [Fact]
    public async Task A_citation_that_points_to_no_source_is_not_saved()
    {
        _llm.Answer = ["Revenue was $5.2m [1]", " and costs fell [9]."];

        var events = await AskAsync("What was revenue?");

        Assert.Single(events.OfType<AskCitation>());
        var answer = _chats.Saved.Single().Answer!;
        Assert.Equal("Revenue was $5.2m [1] and costs fell.", answer.Text);
        Assert.Equal([1], answer.CitedSources.Select(s => s.Number));
    }

    [Fact]
    public async Task A_used_up_budget_refuses_the_question_before_anything_is_paid()
    {
        _budget.Status = new BudgetStatus(10.02m, 10m);

        var events = await AskAsync("What was revenue?");

        var error = Assert.IsType<AskError>(Assert.Single(events));
        Assert.Equal(AskError.BudgetExceeded, error.Code);
        Assert.Null(_llm.PlanUserMessage);
        Assert.Empty(_embeddings.Texts);
        Assert.Empty(_chats.Saved);
    }

    [Fact]
    public async Task The_demos_daily_cap_refuses_the_question_before_anything_is_paid()
    {
        _spendCap.Reached = true;

        var events = await AskAsync("What was revenue?");

        var error = Assert.IsType<AskError>(Assert.Single(events));
        Assert.Equal(
            (AskError.DemoPaused, AskQuestionHandler.DemoPaused),
            (error.Code, error.Message)
        );
        Assert.Null(_llm.PlanUserMessage);
        Assert.Empty(_embeddings.Texts);
        Assert.Empty(_chats.Saved);
    }

    [Fact]
    public async Task A_nearly_used_up_budget_still_answers()
    {
        _budget.Status = new BudgetStatus(9.99m, 10m);

        var events = await AskAsync("What was revenue?");

        Assert.IsType<AskDone>(events[^1]);
    }

    [Fact]
    public async Task The_answer_sees_the_rewritten_question_and_the_sources()
    {
        _llm.Plan = new RouteAnswer
        {
            Route = QuestionRoute.Lookup,
            StandaloneQuery = "Northwind revenue 2024",
        };

        await AskAsync("and in 2024?");

        Assert.Equal(["Northwind revenue 2024"], _embeddings.Texts);
        Assert.Equal("Northwind revenue 2024", _search.Queries.Single().Text);
        Assert.Contains(
            "<question>Northwind revenue 2024</question>",
            _llm.AnswerUserMessage,
            StringComparison.Ordinal
        );
        Assert.Contains(
            "<source id=\"1\" document=\"report.pdf\"",
            _llm.AnswerUserMessage,
            StringComparison.Ordinal
        );
        Assert.Equal("Northwind revenue 2024", _chats.Saved.Single().Answer!.StandaloneQuery);
    }

    [Fact]
    public async Task A_comparison_shares_the_candidates_between_its_sides()
    {
        _llm.Plan = new RouteAnswer
        {
            Route = QuestionRoute.Compare,
            StandaloneQuery = "Compare revenue 2023 and 2024",
            SubQueries = ["revenue 2023", "revenue 2024"],
        };

        await AskAsync("Compare revenue 2023 and 2024");

        Assert.Equal(["revenue 2023", "revenue 2024"], _embeddings.Texts); // one request for both
        Assert.Equal([("revenue 2023", 15), ("revenue 2024", 15)], _search.Queries);
        // Both searches found the same chunk: it is reranked once.
        Assert.Equal([_search.Hit.ChunkId], _sources.Requested);
    }

    [Fact]
    public async Task A_greeting_is_answered_without_a_search_and_saved()
    {
        _llm.Plan = new RouteAnswer { Route = QuestionRoute.Chat, StandaloneQuery = "hello" };

        var events = await AskAsync("hello!");

        Assert.Equal(
            [new AskStep(AskStep.Rewriting), new AskToken(AskQuestionHandler.ChatReply)],
            events[..2]
        );
        Assert.Equal((0.001m, QuestionRoute.Chat), Done(events));
        Assert.Empty(_search.Queries);
        Assert.Null(_llm.AnswerUserMessage);
        var answer = _chats.Saved.Single().Answer!;
        Assert.Equal((AskQuestionHandler.ChatReply, null), (answer.Text, answer.PromptVersion));
    }

    [Fact]
    public async Task Without_sources_the_reply_is_not_found_and_claude_is_not_asked()
    {
        _sources.Sources = [];

        var events = await AskAsync("What is the CEO's shoe size?");

        Assert.Equal(new AskToken(AnswerPrompt.NotFound), events[^2]);
        Assert.IsType<AskDone>(events[^1]);
        Assert.DoesNotContain(new AskStep(AskStep.Answering), events);
        Assert.Null(_llm.AnswerUserMessage);
        Assert.Equal(AnswerPrompt.NotFound, _chats.Saved.Single().Answer!.Text);
    }

    [Fact]
    public async Task An_empty_answer_becomes_a_short_apology()
    {
        _llm.Answer = [];

        var events = await AskAsync("What was revenue?");

        Assert.Equal(new AskToken(AskQuestionHandler.NoAnswer), events[^2]);
        Assert.Equal(AskQuestionHandler.NoAnswer, _chats.Saved.Single().Answer!.Text);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task An_empty_question_is_refused(string? question)
    {
        var events = await AskAsync(question);

        Assert.Equal(AskError.InvalidRequest, Assert.IsType<AskError>(Assert.Single(events)).Code);
        Assert.Null(_llm.PlanUserMessage);
        Assert.Empty(_chats.Saved);
    }

    [Fact]
    public async Task A_too_long_question_is_refused()
    {
        var events = await AskAsync(new string('a', AskQuestionHandler.MaxQuestionLength + 1));

        Assert.Equal(AskError.InvalidRequest, Assert.IsType<AskError>(Assert.Single(events)).Code);
    }

    [Fact]
    public async Task Claude_failing_mid_answer_ends_the_stream_with_an_error_and_keeps_the_costs()
    {
        _llm.Answer = ["Revenue was "];
        _llm.AnswerFailure = new LlmUnavailableException("overloaded", new HttpRequestException());

        var events = await AskAsync("What was revenue?");

        Assert.Equal(new AskToken("Revenue was "), events[^2]);
        var error = Assert.IsType<AskError>(events[^1]);
        Assert.Equal(AskError.Internal, error.Code);
        Assert.DoesNotContain(events, e => e is AskDone);
        // The plan and the embedding were billed: they count towards the budget. No answer is saved.
        var saved = Assert.Single(_chats.Saved);
        Assert.Null(saved.Answer);
        Assert.Equal([LlmPurpose.Route, LlmPurpose.EmbedQuery], saved.Calls.Select(c => c.Purpose));
    }

    [Fact]
    public async Task Without_a_usable_key_the_user_reads_who_can_fix_it()
    {
        _llm.PlanFailure = AiKeyException.Missing(AiProvider.Anthropic);

        var events = await AskAsync("What was revenue?");

        var error = Assert.IsType<AskError>(events[^1]);
        Assert.Equal(AskError.ApiKey, error.Code);
        Assert.Contains("Admin → Settings", error.Message, StringComparison.Ordinal);
        Assert.Empty(_embeddings.Texts); // stopped at the first call: nothing was paid
        Assert.Empty(_chats.Saved);
    }

    [Fact]
    public async Task An_unexpected_failure_does_not_show_its_details()
    {
        _search.Failure = new InvalidOperationException("connection string Password=secret");

        var events = await AskAsync("What was revenue?");

        var error = Assert.IsType<AskError>(events[^1]);
        Assert.Equal(AskError.Internal, error.Code);
        Assert.DoesNotContain("secret", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Failing_to_save_the_answer_is_an_error_not_done()
    {
        _chats.Failure = new InvalidOperationException("database down");

        var events = await AskAsync("What was revenue?");

        Assert.Equal(AskError.Internal, Assert.IsType<AskError>(events[^1]).Code);
        Assert.DoesNotContain(events, e => e is AskDone);
    }

    [Fact]
    public async Task Stop_cancels_the_answer_while_it_streams_and_keeps_the_costs()
    {
        _llm.Answer = ["Revenue was "];
        _llm.HangAfterAnswer = true;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var events = new List<AskEvent>();

        var reading = Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in Handler().AskAsync(Input("What was revenue?"), stop.Token))
            {
                events.Add(item);
                if (item is AskToken)
                    await stop.CancelAsync(); // the user pressed Stop after the first words
            }
        });

        await reading.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.True(_llm.AnswerCancelled);
        Assert.DoesNotContain(events, e => e is AskError or AskDone);
        var saved = Assert.Single(_chats.Saved);
        Assert.Null(saved.Answer);
        Assert.Equal([LlmPurpose.Route, LlmPurpose.EmbedQuery], saved.Calls.Select(c => c.Purpose));
    }

    [Fact]
    public async Task Leaving_the_stream_early_also_stops_the_answer()
    {
        _llm.Answer = ["Revenue was "];
        _llm.HangAfterAnswer = true;

        await foreach (var item in Handler().AskAsync(Input("What was revenue?"), Ct))
        {
            if (item is AskToken)
                break; // the connection dropped: the reader goes away without cancelling
        }

        Assert.True(_llm.AnswerCancelled);
        Assert.Null(Assert.Single(_chats.Saved).Answer);
    }

    private static (decimal, QuestionRoute) Done(List<AskEvent> events)
    {
        var done = Assert.IsType<AskDone>(events[^1]);
        return (done.CostUsd, done.Route);
    }

    private AskInput Input(
        string? question,
        Guid? sessionId = null,
        Guid? clientMessageId = null
    ) => new(User, sessionId, _messageId, question, clientMessageId);

    private async Task<List<AskEvent>> AskAsync(
        string? question,
        Guid? sessionId = null,
        Guid? clientMessageId = null
    )
    {
        var events = new List<AskEvent>();
        await foreach (
            var item in Handler().AskAsync(Input(question, sessionId, clientMessageId), Ct)
        )
            events.Add(item);
        return events;
    }

    private AskQuestionHandler Handler() =>
        new(
            new QuestionPlanner(_llm, TimeProvider.System, NullLogger<QuestionPlanner>.Instance),
            _embeddings,
            _search,
            new NoOpReranker(),
            _sources,
            _llm,
            _chats,
            _budget,
            _spendCap,
            TimeProvider.System,
            NullLogger<AskQuestionHandler>.Instance
        );

    private static LlmUsage Cost(decimal usd) => new("model", 100, 10, 0, 0, usd, 50);

    private sealed class FakeLlm : ILlmClient
    {
        public RouteAnswer Plan { get; set; } =
            new() { Route = QuestionRoute.Lookup, StandaloneQuery = "What was revenue?" };

        public string[] Answer { get; set; } = ["Revenue was $5.2m [1]."];
        public Exception? PlanFailure { get; set; }
        public Exception? AnswerFailure { get; set; }
        public bool HangAfterAnswer { get; set; }

        public string? PlanUserMessage { get; private set; }
        public string? AnswerUserMessage { get; private set; }
        public bool AnswerCancelled { get; private set; }

        public Task<LlmResult<T>> CompleteJsonAsync<T>(
            string systemPrompt,
            string userMessage,
            CancellationToken cancellationToken
        )
            where T : class, new()
        {
            PlanUserMessage = userMessage;
            if (PlanFailure is not null)
                throw PlanFailure;
            return Task.FromResult(new LlmResult<T>((T)(object)Plan, Cost(0.001m)));
        }

        public async IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
            string systemPrompt,
            string userMessage,
            [EnumeratorCancellation] CancellationToken cancellationToken
        )
        {
            AnswerUserMessage = userMessage;
            foreach (var piece in Answer)
                yield return new LlmText(piece);

            if (AnswerFailure is not null)
                throw AnswerFailure;

            if (HangAfterAnswer)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
                }
                finally
                {
                    AnswerCancelled = cancellationToken.IsCancellationRequested;
                }
            }

            yield return new LlmFinished(Cost(0.002m), true, 900);
        }
    }

    private sealed class FakeEmbeddings : IEmbeddingService
    {
        public List<string> Texts { get; } = [];
        public string Model => "test-embedding";

        public Task<EmbeddingBatch> EmbedAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken
        )
        {
            Texts.AddRange(texts);
            return Task.FromResult(
                new EmbeddingBatch([.. texts.Select(_ => new float[] { 1, 0 })], 5, 0.0001m)
            );
        }
    }

    private sealed class FakeSearch : IHybridSearch
    {
        public SearchHit Hit { get; } =
            new(Guid.CreateVersion7(), 0.03, 1, 1, "Revenue was $5.2m.");
        public List<(string Text, int Limit)> Queries { get; } = [];
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<SearchHit>> SearchAsync(
            string queryText,
            float[] queryVector,
            int limit,
            CancellationToken cancellationToken
        )
        {
            Queries.Add((queryText, limit));
            return Failure is not null
                ? throw Failure
                : Task.FromResult<IReadOnlyList<SearchHit>>([Hit]);
        }
    }

    private sealed class FakeSourceLoader : ISourceLoader
    {
        public IReadOnlyList<Source> Sources { get; set; } =
        [
            new Source(
                1,
                Report,
                "report.pdf",
                3,
                4,
                "Revenue was $5.2m.",
                [new SourceMatch(Guid.CreateVersion7(), [new BoundingBox(4, 72, 400, 450, 90)])]
            ),
        ];

        public List<Guid> Requested { get; } = [];

        public Task<IReadOnlyList<Source>> LoadAsync(
            IReadOnlyList<Guid> childIdsBestFirst,
            CancellationToken cancellationToken
        )
        {
            Requested.AddRange(childIdsBestFirst);
            return Task.FromResult(Sources);
        }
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

    private sealed class FakeChatStore : IChatStore
    {
        /// <summary>The chats this user has: anything else is unknown.</summary>
        public Dictionary<Guid, IReadOnlyList<ChatTurn>> Histories { get; } = [];

        public List<ChatExchange> Saved { get; } = [];
        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<ChatTurn>?> LoadHistoryAsync(
            Guid sessionId,
            Guid userId,
            int maxMessages,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                userId == User && Histories.TryGetValue(sessionId, out var turns) ? turns : null
            );

        public Task SaveAsync(ChatExchange exchange, CancellationToken cancellationToken)
        {
            // The answer fails to save, the costs-only retry after it does not.
            if (Failure is not null && exchange.Answer is not null)
                throw Failure;

            Saved.Add(exchange);
            return Task.CompletedTask;
        }
    }
}
