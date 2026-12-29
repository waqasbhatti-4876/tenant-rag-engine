using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>
/// One step of a run. When a run repeats work after a crash, a completed step is reused:
/// its model calls are not paid for twice.
/// </summary>
public sealed class AgentStep : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }

    /// <summary>E.g. planner, or rules#2 for the second revision. Unique per run.</summary>
    public string StepKey { get; private set; } = null!;

    public AgentStepStatus Status { get; private set; }

    /// <summary>The typed result as JSON; null until completed.</summary>
    public string? Output { get; private set; }

    /// <summary>E.g. compliance.v1; null for steps without a model.</summary>
    public string? PromptVersion { get; private set; }

    /// <summary>Counted by the MCP server, directly in the database.</summary>
    public int ToolCalls { get; private set; }

    public int LatencyMs { get; private set; }
    public DateTimeOffset StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    private AgentStep() { } // used by EF Core

    public static AgentStep Start(
        Guid tenantId,
        Guid runId,
        string stepKey,
        string? promptVersion,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));
        ArgumentException.ThrowIfNullOrWhiteSpace(stepKey);

        return new AgentStep
        {
            TenantId = tenantId,
            RunId = runId,
            StepKey = stepKey,
            Status = AgentStepStatus.Running,
            PromptVersion = promptVersion,
            StartedAt = now,
        };
    }

    /// <summary>
    /// Starts again after a crash or an error. The step gets its tool calls back; those of the run
    /// keep counting, so a step that crashes again and again still reaches a limit.
    /// </summary>
    public void Restart(string? promptVersion, DateTimeOffset now)
    {
        if (Status == AgentStepStatus.Completed)
            throw new DomainException($"Step {StepKey} is completed: use its output.");

        Status = AgentStepStatus.Running;
        PromptVersion = promptVersion;
        ToolCalls = 0;
        LatencyMs = 0;
        StartedAt = now;
        FinishedAt = null;
    }

    public void Complete(string output, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(output);
        Finish(AgentStepStatus.Completed, now);
        Output = output;
    }

    public void Fail(DateTimeOffset now) => Finish(AgentStepStatus.Failed, now);

    private void Finish(AgentStepStatus status, DateTimeOffset now)
    {
        if (Status != AgentStepStatus.Running)
            throw new DomainException($"Step {StepKey} is not running; it is {Status}.");
        Status = status;
        LatencyMs = (int)(now - StartedAt).TotalMilliseconds;
        FinishedAt = now;
    }
}
