using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Chat;
using TenantRag.Application.Evals;
using TenantRag.Application.Llm;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Evals;

public sealed class EvalRunsTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private Tenant _acme = null!;
    private Document _report = null!;
    private GoldenQuestion _occupancy = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _acme = NewTenant("acme");
        var alice = NewUser(_acme, "alice");
        _report = Document.Create(
            _acme.Id,
            alice.Id,
            "report.pdf",
            Guid.CreateVersion7().ToString("N"),
            100,
            Now
        );
        _occupancy = GoldenQuestion.Create(
            _acme.Id,
            "nw-001",
            new GoldenEntry(
                "What was the occupancy rate?",
                GoldenCategory.Lookup,
                "99.5%.",
                _report.Id,
                [11],
                ["99.5"],
                []
            )
        );

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, alice, _report, _occupancy);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_run_is_queued_started_once_saved_with_its_costs_and_finished()
    {
        var queued = await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.None, Ct));
        Assert.Equal(EvalQueueOutcome.Queued, queued.Outcome);
        var runId = queued.RunId!.Value;

        var start = await UseAsync(_acme, runs => runs.StartAsync(runId, Ct));
        Assert.Equal(EvalReranker.None, start!.Reranker);
        Assert.Equal(["nw-001"], start.Questions.Select(q => q.Key));

        var outcome = new EvalOutcome(
            "Lookup",
            "Occupancy was 99.5% [1].",
            [Guid.CreateVersion7()],
            [],
            1,
            null,
            [],
            0.003m,
            1200,
            null,
            new JudgeVerdict(4, 5, ["It rose in 2025."], "One claim has no source.")
        );
        ModelCall[] calls =
        [
            new(LlmPurpose.Route, Usage(0.001m)),
            new(LlmPurpose.Answer, Usage(0.0019m)),
            new(LlmPurpose.Judge, Usage(0.0001m)),
        ];
        await UseAsync(_acme, runs =>
            runs.SaveResultAsync(runId, start.Questions[0], outcome, calls, Ct)
        );
        await UseAsync(_acme, runs =>
            runs.FinishAsync(runId, new EvalScores(1, 1, 1, 0, 0, 4, 5, 0.003m), Ct)
        );

        var run = Assert.Single(await UseAsync(_acme, runs => runs.ListAsync(Ct)));
        Assert.Equal(
            (EvalRunStatus.Finished, 1, 1, 0.003m),
            (run.Status, run.Questions, run.Passed, run.TotalCostUsd)
        );
        Assert.Equal(
            ("judge.v1", 4.0, 5.0),
            (run.JudgePromptVersion, run.Faithfulness, run.Relevance)
        );
        Assert.Equal(new EvalCalibration(0, null, null), run.Calibration);
        var result = Assert.Single(
            (await UseAsync(_acme, runs => runs.ListResultsAsync(runId, Ct)))!
        );
        Assert.Equal(
            ("nw-001", "Occupancy was 99.5% [1].", 1, true),
            (result.Key, result.Answer, result.SearchHitRank, result.Passed)
        );
        Assert.Equal(
            (4, 5, "One claim has no source."),
            (result.Faithfulness, result.Relevance, result.JudgeReason)
        );
        Assert.Equal(["It rose in 2025."], result.UnsupportedClaims);

        // The costs count towards the budget, as calls without a chat message.
        await using var migrator = db.CreateMigrationContext();
        var costs = await migrator
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => c.TenantId == _acme.Id)
            .Select(c => new { c.CostUsd, c.MessageId })
            .ToListAsync(Ct);
        Assert.Equal(0.003m, costs.Sum(c => c.CostUsd));
        Assert.All(costs, c => Assert.Null(c.MessageId));

        // Hangfire may start the job twice: the second start asks nothing.
        Assert.Null(await UseAsync(_acme, runs => runs.StartAsync(runId, Ct)));
    }

    [Fact]
    public async Task A_run_that_was_running_when_its_process_stopped_is_failed_not_started_again()
    {
        var runId = (await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.CrossEncoder, Ct)))
            .RunId!
            .Value;
        await UseAsync(_acme, runs => runs.StartAsync(runId, Ct));

        Assert.Null(await UseAsync(_acme, runs => runs.StartAsync(runId, Ct)));

        var run = Assert.Single(await UseAsync(_acme, runs => runs.ListAsync(Ct)));
        Assert.Equal(EvalRunStatus.Failed, run.Status);
        Assert.Contains("shut down", run.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_run_at_a_time_and_only_with_golden_questions()
    {
        var empty = NewTenant("empty");
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.Add(empty);
            await migrator.SaveChangesAsync(Ct);
        }

        Assert.Equal(
            EvalQueueOutcome.NoGoldenQuestions,
            (await UseAsync(empty, runs => runs.QueueAsync(EvalReranker.CrossEncoder, Ct))).Outcome
        );
        Assert.Equal(
            EvalQueueOutcome.Queued,
            (await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.CrossEncoder, Ct))).Outcome
        );
        Assert.Equal(
            EvalQueueOutcome.RunInProgress,
            (await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.None, Ct))).Outcome
        );
    }

    [Fact]
    public async Task A_run_left_queued_for_hours_no_longer_blocks_a_new_one()
    {
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.Add(
                EvalRun.Queue(
                    _acme.Id,
                    EvalReranker.CrossEncoder,
                    "answer.v1",
                    "judge.v1",
                    DateTimeOffset.UtcNow.AddHours(-3)
                )
            );
            await migrator.SaveChangesAsync(Ct);
        }

        var queued = await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.CrossEncoder, Ct));

        Assert.Equal(EvalQueueOutcome.Queued, queued.Outcome);
    }

    [Fact]
    public async Task Locate_finds_the_document_and_pages_of_the_tenants_chunks()
    {
        var parent = Chunk.CreateParent(
            _acme.Id,
            _report.Id,
            0,
            "Leasing",
            "Occupancy...",
            100,
            10,
            12,
            []
        );
        var child = Chunk.CreateChild(parent, 0, "Occupancy was 99.5%.", 10, 11, 11, []);
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(parent, child);
            await migrator.SaveChangesAsync(Ct);
        }

        var deleted = Guid.CreateVersion7();
        var places = await UseAsync(_acme, runs => runs.LocateAsync([child.Id, deleted], Ct));
        var others = await UseAsync(NewTenantId(), runs => runs.LocateAsync([child.Id], Ct));

        Assert.Equal(new RetrievedPassage(_report.Id, 11, 11), Assert.Single(places).Value);
        Assert.Empty(others);
    }

    [Fact]
    public async Task Scores_by_hand_are_saved_and_the_run_shows_how_often_the_judge_agreed()
    {
        GoldenQuestion[] more =
        [
            Golden("nw-002", GoldenCategory.Lookup),
            Golden("nw-003", GoldenCategory.Lookup),
            Golden("nw-004", GoldenCategory.Unanswerable),
        ];
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(more);
            await migrator.SaveChangesAsync(Ct);
        }

        var runId = (await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.None, Ct)))
            .RunId!
            .Value;
        var start = (await UseAsync(_acme, runs => runs.StartAsync(runId, Ct)))!;
        var byKey = start.Questions.ToDictionary(q => q.Key);
        // Judge 5/5, judge 2/4, judge down, and a question that failed.
        (string Key, EvalOutcome Outcome)[] saved =
        [
            ("nw-001", Answered(new JudgeVerdict(5, 5, [], "Supported."))),
            ("nw-002", Answered(new JudgeVerdict(2, 4, ["A"], "Wrong figure."))),
            ("nw-003", Answered(null)),
            ("nw-004", new EvalOutcome(null, null, [], [], null, null, [], 0m, 10, "Down.", null)),
        ];
        foreach (var (key, outcome) in saved)
        {
            await UseAsync(_acme, runs => runs.SaveResultAsync(runId, byKey[key], outcome, [], Ct));
        }

        Task<HandScoreOutcome> ScoreAsync(string key, int f, int r) =>
            UseAsync(_acme, runs => runs.ScoreByHandAsync(runId, key, f, r, Ct));
        Assert.Equal(HandScoreOutcome.Saved, await ScoreAsync("nw-001", 1, 1));
        Assert.Equal(HandScoreOutcome.Saved, await ScoreAsync("nw-001", 4, 2)); // the second replaces the first
        Assert.Equal(HandScoreOutcome.Saved, await ScoreAsync("nw-002", 5, 4));
        Assert.Equal(HandScoreOutcome.Saved, await ScoreAsync("nw-003", 3, 3));
        Assert.Equal(HandScoreOutcome.NoAnswer, await ScoreAsync("nw-004", 3, 3));
        Assert.Equal(HandScoreOutcome.NotFound, await ScoreAsync("nw-999", 3, 3));
        Assert.Equal(
            HandScoreOutcome.NotFound,
            await UseAsync(NewTenantId(), runs => runs.ScoreByHandAsync(runId, "nw-001", 3, 3, Ct))
        );

        var results = (await UseAsync(_acme, runs => runs.ListResultsAsync(runId, Ct)))!;
        Assert.Equal((4, 2), (results[0].HumanFaithfulness, results[0].HumanRelevance));
        // Three scored by hand, two of them also judged: faithfulness 5 vs 4 agrees, 2 vs 5 does not;
        // relevance 5 vs 2 does not, 4 vs 4 does.
        var run = Assert.Single(await UseAsync(_acme, runs => runs.ListAsync(Ct)));
        Assert.Equal(new EvalCalibration(3, 0.5, 0.5), run.Calibration);
    }

    [Fact]
    public async Task Another_tenants_runs_are_out_of_reach()
    {
        var runId = (await UseAsync(_acme, runs => runs.QueueAsync(EvalReranker.CrossEncoder, Ct)))
            .RunId!
            .Value;
        var globex = NewTenant("globex");
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.Add(globex);
            await migrator.SaveChangesAsync(Ct);
        }

        Assert.Empty(await UseAsync(globex, runs => runs.ListAsync(Ct)));
        Assert.Null(await UseAsync(globex, runs => runs.ListResultsAsync(runId, Ct)));
        Assert.Null(await UseAsync(globex, runs => runs.StartAsync(runId, Ct)));
    }

    private Task<T> UseAsync<T>(Tenant tenant, Func<IEvalRuns, Task<T>> use) =>
        UseAsync(tenant.Id, use);

    private async Task<T> UseAsync<T>(Guid tenantId, Func<IEvalRuns, Task<T>> use)
    {
        await using var scope = db.CreateScope(tenantId);
        return await use(scope.ServiceProvider.GetRequiredService<IEvalRuns>());
    }

    private async Task UseAsync(Tenant tenant, Func<IEvalRuns, Task> use)
    {
        await using var scope = db.CreateScope(tenant.Id);
        await use(scope.ServiceProvider.GetRequiredService<IEvalRuns>());
    }

    private static Guid NewTenantId() => Guid.CreateVersion7();

    private GoldenQuestion Golden(string key, GoldenCategory category) =>
        GoldenQuestion.Create(
            _acme.Id,
            key,
            new GoldenEntry(
                $"Question {key}?",
                category,
                category == GoldenCategory.Unanswerable
                    ? "I couldn't find this in your documents."
                    : "An answer.",
                category == GoldenCategory.Unanswerable ? null : _report.Id,
                category == GoldenCategory.Unanswerable ? [] : [1],
                [],
                []
            )
        );

    private static EvalOutcome Answered(JudgeVerdict? verdict) =>
        new("Lookup", "An answer [1].", [], [], null, null, [], 0.001m, 900, null, verdict);

    private static LlmUsage Usage(decimal usd) => new("model", 100, 10, 0, 0, usd, 50);

    private static Tenant NewTenant(string name) =>
        Tenant.Create(name, $"{name}-{Guid.CreateVersion7():N}", 10m, Now);

    private static User NewUser(Tenant tenant, string name) =>
        User.Create(
            tenant.Id,
            $"{name}-{Guid.CreateVersion7():N}@test.demo",
            "hash",
            name,
            UserRole.TenantAdmin,
            Now
        );
}
