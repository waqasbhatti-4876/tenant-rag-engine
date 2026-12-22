using Microsoft.Extensions.Logging.Abstractions;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;

namespace TenantRag.Application.UnitTests.Questions;

public sealed class QuestionPlannerTests
{
    private static readonly LlmUsage Usage = new("test-model", 500, 50, 0, 0, 0.0001m, 300);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lookup_searches_once_for_the_rewritten_question()
    {
        var llm = new FakeLlm(Answer(QuestionRoute.Lookup, "What was revenue in 2023?"));

        var (plan, usage) = await Planner(llm).PlanAsync("and in 2023?", [], Ct);

        Assert.Equal(QuestionRoute.Lookup, plan.Route);
        Assert.Equal(["What was revenue in 2023?"], plan.Searches);
        Assert.Equal(Usage, usage);
    }

    [Fact]
    public async Task Compare_searches_once_per_side()
    {
        var llm = new FakeLlm(
            Answer(QuestionRoute.Compare, "Compare 2024 and 2023", "revenue 2024", "revenue 2023")
        );

        var (plan, _) = await Planner(llm).PlanAsync("compare them", [], Ct);

        Assert.Equal("Compare 2024 and 2023", plan.StandaloneQuery);
        Assert.Equal(["revenue 2024", "revenue 2023"], plan.Searches);
    }

    [Fact]
    public async Task Chat_searches_nothing_even_if_the_model_adds_queries()
    {
        var llm = new FakeLlm(Answer(QuestionRoute.Chat, "Hello", "hello", "hi"));

        var (plan, _) = await Planner(llm).PlanAsync("Hello", [], Ct);

        Assert.Equal(QuestionRoute.Chat, plan.Route);
        Assert.Empty(plan.Searches);
    }

    [Fact]
    public async Task Compare_with_only_one_different_side_becomes_a_lookup()
    {
        var llm = new FakeLlm(
            Answer(QuestionRoute.Compare, "Revenue 2024?", "revenue 2024", "Revenue 2024 ", " ")
        );

        var (plan, _) = await Planner(llm).PlanAsync("q", [], Ct);

        Assert.Equal(QuestionRoute.Lookup, plan.Route);
        Assert.Equal(["Revenue 2024?"], plan.Searches);
    }

    [Fact]
    public async Task Compare_never_runs_more_than_three_searches()
    {
        var llm = new FakeLlm(Answer(QuestionRoute.Compare, "q", "a", "b", "c", "d", "e"));

        var (plan, _) = await Planner(llm).PlanAsync("q", [], Ct);

        Assert.Equal(["a", "b", "c"], plan.Searches);
    }

    [Fact]
    public async Task An_empty_rewrite_keeps_the_question_as_typed()
    {
        var (plan, _) = await Planner(new FakeLlm(Answer(QuestionRoute.Lookup, " ")))
            .PlanAsync("my question", [], Ct);

        Assert.Equal(["my question"], plan.Searches);
    }

    [Fact]
    public async Task No_plan_from_the_model_is_a_lookup_as_typed_but_the_cost_still_counts()
    {
        var (plan, usage) = await Planner(new FakeLlm(null)).PlanAsync("my question", [], Ct);

        Assert.Equal(["my question"], plan.Searches);
        Assert.Equal(Usage, usage);
    }

    [Fact]
    public async Task Claude_being_down_is_a_lookup_as_typed()
    {
        var llm = new FakeLlm(null)
        {
            Failure = new LlmUnavailableException("down", new HttpRequestException()),
        };

        var (plan, usage) = await Planner(llm).PlanAsync("my question", [], Ct);

        Assert.Equal(["my question"], plan.Searches);
        Assert.Null(usage);
    }

    [Fact]
    public async Task Claude_being_too_slow_is_a_lookup_as_typed()
    {
        var llm = new FakeLlm(null) { Hangs = true };

        var (plan, usage) = await Planner(llm, new ImpatientTime())
            .PlanAsync("my question", [], Ct);

        Assert.Equal(["my question"], plan.Searches);
        Assert.Null(usage); // we gave up; a late answer would have had one
    }

    [Fact]
    public async Task Stop_stops_instead_of_searching()
    {
        var llm = new FakeLlm(null) { Hangs = true };
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Planner(llm).PlanAsync("my question", [], stop.Token)
        );
    }

    [Fact]
    public async Task Sends_the_last_six_messages_shortened_and_the_question()
    {
        var llm = new FakeLlm(Answer(QuestionRoute.Lookup, "q"));
        var history = Enumerable
            .Range(1, 8)
            .Select(i => new ChatTurn(
                FromUser: i % 2 == 1,
                $"message-{i} " + new string('x', 2_000)
            ))
            .ToList();

        await Planner(llm).PlanAsync("and in 2023?", history, Ct);

        Assert.DoesNotContain("message-2 ", llm.UserMessage);
        Assert.Contains("User: message-3 ", llm.UserMessage);
        Assert.Contains("Assistant: message-8 ", llm.UserMessage);
        Assert.Contains("<question>and in 2023?</question>", llm.UserMessage);
        Assert.InRange(llm.UserMessage.Length, 6_000, 6_500); // 6 × 1,000, not 6 × 2,000
        Assert.Contains("standaloneQuery", llm.SystemPrompt); // the real prompt file was found
    }

    private static QuestionPlanner Planner(ILlmClient llm, TimeProvider? time = null) =>
        new(llm, time ?? TimeProvider.System, NullLogger<QuestionPlanner>.Instance);

    private static RouteAnswer Answer(QuestionRoute route, string query, params string[] subQueries)
    {
        return new()
        {
            Route = route,
            StandaloneQuery = query,
            SubQueries = [.. subQueries],
        };
    }

    private sealed class FakeLlm(RouteAnswer? answer) : ILlmClient
    {
        public Exception? Failure { get; init; }
        public bool Hangs { get; init; }
        public string SystemPrompt { get; private set; } = "";
        public string UserMessage { get; private set; } = "";

        public async Task<LlmResult<T>> CompleteJsonAsync<T>(
            string systemPrompt,
            string userMessage,
            CancellationToken cancellationToken
        )
            where T : class, new()
        {
            (SystemPrompt, UserMessage) = (systemPrompt, userMessage);
            if (Hangs)
                await Task.Delay(TimeSpan.FromMinutes(1), cancellationToken);
            return Failure is not null
                ? throw Failure
                : new LlmResult<T>((T?)(object?)answer, Usage);
        }

        public IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
            string systemPrompt,
            string userMessage,
            CancellationToken cancellationToken
        ) => throw new NotSupportedException("The planner never streams.");
    }

    /// <summary>Every timer rings after 20 ms, so the test does not wait 5 seconds for the deadline.</summary>
    private sealed class ImpatientTime : TimeProvider
    {
        public override ITimer CreateTimer(
            TimerCallback callback,
            object? state,
            TimeSpan dueTime,
            TimeSpan period
        ) => base.CreateTimer(callback, state, TimeSpan.FromMilliseconds(20), period);
    }
}
