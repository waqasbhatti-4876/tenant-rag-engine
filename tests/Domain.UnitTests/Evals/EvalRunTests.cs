using TenantRag.Domain.Common;
using TenantRag.Domain.Evals;

namespace TenantRag.Domain.UnitTests.Evals;

public sealed class EvalRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_run_is_queued_started_and_finished_with_its_scores()
    {
        var run = EvalRun.Queue(Guid.CreateVersion7(), EvalReranker.None, "answer.v1", Now);
        Assert.Equal(EvalRunStatus.Queued, run.Status);

        run.Start(35, Now.AddSeconds(5));
        run.Finish(new EvalScores(30, 0.8, 0.5, 0.9, 0.75, 0.42m), Now.AddMinutes(6));

        Assert.Equal(EvalRunStatus.Finished, run.Status);
        Assert.Equal((35, 30, 0.42m), (run.Questions, run.Passed, run.TotalCostUsd));
        Assert.Equal(
            (0.8, 0.5, 0.9, 0.75),
            (run.SearchRecallAt5, run.SearchMrr, run.RecallAt5, run.Mrr)
        );
        Assert.Equal((Now.AddSeconds(5), Now.AddMinutes(6)), (run.StartedAt, run.FinishedAt));
        Assert.Equal((EvalReranker.None, "answer.v1"), (run.Reranker, run.PromptVersion));
    }

    [Fact]
    public void A_run_starts_once_and_finishes_only_while_running()
    {
        var run = EvalRun.Queue(Guid.CreateVersion7(), EvalReranker.CrossEncoder, "answer.v1", Now);
        var scores = new EvalScores(0, 0, 0, 0, 0, 0m);

        Assert.Throws<DomainException>(() => run.Finish(scores, Now));
        run.Start(1, Now);
        Assert.Throws<DomainException>(() => run.Start(1, Now));
    }

    [Fact]
    public void A_failed_run_keeps_its_error_and_what_it_cost()
    {
        var run = EvalRun.Queue(Guid.CreateVersion7(), EvalReranker.CrossEncoder, "answer.v1", Now);
        run.Start(35, Now);

        run.Fail("The monthly AI budget is used up.", 0.12m, Now.AddMinutes(1));

        Assert.Equal(EvalRunStatus.Failed, run.Status);
        Assert.Equal(("The monthly AI budget is used up.", 0.12m), (run.Error, run.TotalCostUsd));
        Assert.Throws<DomainException>(() => run.Fail("again", 0m, Now));
        Assert.Throws<DomainException>(() => run.Finish(new EvalScores(0, 0, 0, 0, 0, 0m), Now));
    }

    [Fact]
    public void A_queued_run_can_fail_before_it_starts()
    {
        var run = EvalRun.Queue(Guid.CreateVersion7(), EvalReranker.CrossEncoder, "answer.v1", Now);

        run.Fail("The CrossEncoder reranker is switched off here (Reranker:Mode).", 0m, Now);

        Assert.Equal(EvalRunStatus.Failed, run.Status);
        Assert.Null(run.StartedAt);
    }

    [Fact]
    public void A_result_keeps_the_question_as_it_was_and_passes_only_without_failures()
    {
        var question = GoldenQuestion.Create(
            Guid.CreateVersion7(),
            "nw-001",
            new GoldenEntry(
                "What was the occupancy rate?",
                GoldenCategory.Lookup,
                "99.5%.",
                Guid.CreateVersion7(),
                [11],
                ["99.5"],
                []
            )
        );
        var runId = Guid.CreateVersion7();
        var passed = Outcome([], error: null);

        var result = EvalResult.Record(runId, question, passed, Now);

        Assert.Equal(
            (question.TenantId, runId, question.Id),
            (result.TenantId, result.RunId, result.GoldenQuestionId)
        );
        Assert.Equal(("nw-001", "What was the occupancy rate?"), (result.Key, result.Question));
        Assert.True(result.Passed);
        Assert.False(
            EvalResult.Record(runId, question, Outcome(["missing \"99.5\""], null), Now).Passed
        );
        Assert.False(
            EvalResult
                .Record(runId, question, Outcome([], "The answer service is down."), Now)
                .Passed
        );
    }

    private static EvalOutcome Outcome(IReadOnlyList<string> failed, string? error) =>
        new("Lookup", "Occupancy was 99.5% [1].", [], [], 3, 1, failed, 0.01m, 900, error);
}
