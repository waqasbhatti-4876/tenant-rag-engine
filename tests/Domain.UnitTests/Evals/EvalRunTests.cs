using TenantRag.Domain.Common;
using TenantRag.Domain.Evals;

namespace TenantRag.Domain.UnitTests.Evals;

public sealed class EvalRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 26, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_run_is_queued_started_and_finished_with_its_scores()
    {
        var run = EvalRun.Queue(
            Guid.CreateVersion7(),
            EvalReranker.None,
            "answer.v1",
            "judge.v1",
            Now
        );
        Assert.Equal(EvalRunStatus.Queued, run.Status);

        run.Start(35, Now.AddSeconds(5));
        run.Finish(new EvalScores(30, 0.8, 0.5, 0.9, 0.75, 4.5, 3.9, 0.42m), Now.AddMinutes(6));

        Assert.Equal(EvalRunStatus.Finished, run.Status);
        Assert.Equal((35, 30, 0.42m), (run.Questions, run.Passed, run.TotalCostUsd));
        Assert.Equal(
            (0.8, 0.5, 0.9, 0.75),
            (run.SearchRecallAt5, run.SearchMrr, run.RecallAt5, run.Mrr)
        );
        Assert.Equal((Now.AddSeconds(5), Now.AddMinutes(6)), (run.StartedAt, run.FinishedAt));
        Assert.Equal((4.5, 3.9), (run.Faithfulness, run.Relevance));
        Assert.Equal(
            (EvalReranker.None, "answer.v1", "judge.v1"),
            (run.Reranker, run.PromptVersion, run.JudgePromptVersion)
        );
    }

    [Fact]
    public void A_run_starts_once_and_finishes_only_while_running()
    {
        var run = EvalRun.Queue(
            Guid.CreateVersion7(),
            EvalReranker.CrossEncoder,
            "answer.v1",
            "judge.v1",
            Now
        );
        var scores = new EvalScores(0, 0, 0, 0, 0, null, null, 0m);

        Assert.Throws<DomainException>(() => run.Finish(scores, Now));
        run.Start(1, Now);
        Assert.Throws<DomainException>(() => run.Start(1, Now));
    }

    [Fact]
    public void A_failed_run_keeps_its_error_and_what_it_cost()
    {
        var run = EvalRun.Queue(
            Guid.CreateVersion7(),
            EvalReranker.CrossEncoder,
            "answer.v1",
            "judge.v1",
            Now
        );
        run.Start(35, Now);

        run.Fail("The monthly AI budget is used up.", 0.12m, Now.AddMinutes(1));

        Assert.Equal(EvalRunStatus.Failed, run.Status);
        Assert.Equal(("The monthly AI budget is used up.", 0.12m), (run.Error, run.TotalCostUsd));
        Assert.Throws<DomainException>(() => run.Fail("again", 0m, Now));
        Assert.Throws<DomainException>(() =>
            run.Finish(new EvalScores(0, 0, 0, 0, 0, null, null, 0m), Now)
        );
    }

    [Fact]
    public void A_queued_run_can_fail_before_it_starts()
    {
        var run = EvalRun.Queue(
            Guid.CreateVersion7(),
            EvalReranker.CrossEncoder,
            "answer.v1",
            "judge.v1",
            Now
        );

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

    [Fact]
    public void A_result_keeps_the_judges_verdict_and_takes_a_score_by_hand()
    {
        var verdict = new JudgeVerdict(3, 5, ["Occupancy was 99.9%."], "One figure is off.");
        var result = EvalResult.Record(
            Guid.CreateVersion7(),
            Occupancy(),
            Outcome([], null, verdict),
            Now
        );

        Assert.Equal((3, 5), (result.Faithfulness, result.Relevance));
        Assert.Equal(["Occupancy was 99.9%."], result.UnsupportedClaims);
        Assert.Equal("One figure is off.", result.JudgeReason);
        Assert.Equal((null, null), (result.HumanFaithfulness, result.HumanRelevance));

        result.ScoreByHand(2, 4);

        Assert.Equal((2, 4), (result.HumanFaithfulness, result.HumanRelevance));
        Assert.Equal((3, 5), (result.Faithfulness, result.Relevance)); // the judge's stay
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(6, 3)]
    [InlineData(3, 0)]
    [InlineData(3, 6)]
    public void A_score_by_hand_is_from_1_to_5(int faithfulness, int relevance)
    {
        var result = EvalResult.Record(Guid.CreateVersion7(), Occupancy(), Outcome([], null), Now);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            result.ScoreByHand(faithfulness, relevance)
        );
    }

    [Fact]
    public void A_question_that_failed_has_no_answer_to_score()
    {
        var outcome = new EvalOutcome(null, null, [], [], null, null, [], 0m, 900, "Down.", null);
        var result = EvalResult.Record(Guid.CreateVersion7(), Occupancy(), outcome, Now);

        Assert.Throws<DomainException>(() => result.ScoreByHand(4, 4));
    }

    private static GoldenQuestion Occupancy() =>
        GoldenQuestion.Create(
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

    private static EvalOutcome Outcome(
        IReadOnlyList<string> failed,
        string? error,
        JudgeVerdict? verdict = null
    ) =>
        new("Lookup", "Occupancy was 99.5% [1].", [], [], 3, 1, failed, 0.01m, 900, error, verdict);
}
