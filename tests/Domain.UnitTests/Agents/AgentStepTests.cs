using TenantRag.Domain.Agents;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.UnitTests.Agents;

public class AgentStepTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly Guid RunId = Guid.CreateVersion7();

    private static AgentStep NewStep() =>
        AgentStep.Start(TenantId, RunId, "compliance", "compliance.v1", Now);

    [Fact]
    public void A_step_starts_without_output_and_completes_with_it()
    {
        var step = NewStep();
        Assert.Equal((TenantId, RunId), (step.TenantId, step.RunId));
        Assert.Equal(("compliance", "compliance.v1"), (step.StepKey, step.PromptVersion));
        Assert.Equal((AgentStepStatus.Running, Now), (step.Status, step.StartedAt));
        Assert.Null(step.Output);

        step.Complete("""{"ok":true}""", Now.AddSeconds(2));

        Assert.Equal(AgentStepStatus.Completed, step.Status);
        Assert.Equal("""{"ok":true}""", step.Output);
        Assert.Equal((2000, Now.AddSeconds(2)), (step.LatencyMs, step.FinishedAt));
    }

    [Fact]
    public void A_completed_step_is_never_done_again()
    {
        var step = NewStep();
        step.Complete("{}", Now);

        Assert.Throws<DomainException>(() => step.Restart("compliance.v2", Now));
        Assert.Throws<DomainException>(() => step.Complete("[]", Now));
        Assert.Throws<DomainException>(() => step.Fail(Now));
        Assert.Equal((AgentStepStatus.Completed, "{}"), (step.Status, step.Output));
    }

    [Fact]
    public void A_failed_step_can_start_again()
    {
        var step = NewStep();
        step.Fail(Now.AddSeconds(3));
        Assert.Equal((AgentStepStatus.Failed, 3000), (step.Status, step.LatencyMs));
        Assert.Throws<DomainException>(() => step.Complete("{}", Now));

        step.Restart("compliance.v2", Now.AddMinutes(1));

        Assert.Equal((AgentStepStatus.Running, "compliance.v2"), (step.Status, step.PromptVersion));
        Assert.Equal((Now.AddMinutes(1), 0), (step.StartedAt, step.LatencyMs));
        Assert.Null(step.FinishedAt);
    }

    [Fact]
    public void A_step_whose_worker_died_can_start_again()
    {
        var step = NewStep(); // still Running: nobody was left to say it failed

        step.Restart("compliance.v1", Now.AddMinutes(5));
        step.Complete("{}", Now.AddMinutes(6));

        Assert.Equal(60_000, step.LatencyMs); // from the second start
    }

    [Fact]
    public void A_step_needs_its_ids_a_key_and_an_output()
    {
        Assert.Throws<ArgumentException>(() => AgentStep.Start(Guid.Empty, RunId, "k", null, Now));
        Assert.Throws<ArgumentException>(() =>
            AgentStep.Start(TenantId, Guid.Empty, "k", null, Now)
        );
        Assert.Throws<ArgumentException>(() => AgentStep.Start(TenantId, RunId, " ", null, Now));

        var step = NewStep();
        Assert.Throws<ArgumentException>(() => step.Complete(" ", Now));
        Assert.Equal(AgentStepStatus.Running, step.Status);
    }

    [Fact]
    public void An_event_keeps_what_happened()
    {
        var e = AgentEvent.Create(
            TenantId,
            RunId,
            7,
            "compliance",
            AgentEventType.ToolCalled,
            "search_documents",
            """{"query":"signature"}""",
            Now
        );

        Assert.Equal((TenantId, RunId, 7), (e.TenantId, e.RunId, e.Seq));
        Assert.Equal(("compliance", AgentEventType.ToolCalled), (e.StepKey, e.Type));
        Assert.Equal(("search_documents", """{"query":"signature"}"""), (e.Title, e.Data));
        Assert.Equal(Now, e.CreatedAt);
    }

    [Fact]
    public void An_event_needs_its_ids_a_number_and_a_title()
    {
        static void Create(Guid tenantId, Guid runId, int seq, string title) =>
            AgentEvent.Create(tenantId, runId, seq, null, AgentEventType.Paused, title, null, Now);

        Assert.Throws<ArgumentException>(() => Create(Guid.Empty, RunId, 1, "Paused"));
        Assert.Throws<ArgumentException>(() => Create(TenantId, Guid.Empty, 1, "Paused"));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(TenantId, RunId, 0, "Paused"));
        Assert.Throws<ArgumentException>(() => Create(TenantId, RunId, 1, " "));
    }
}
