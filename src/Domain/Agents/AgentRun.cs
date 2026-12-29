using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>
/// One due diligence check of a deal. A worker may only change it while it holds the lease, so two
/// workers can never advance the same run.
/// </summary>
public sealed class AgentRun : Entity, ITenantOwned
{
    /// <summary>A deal can have one run in these states.</summary>
    public static readonly IReadOnlyList<AgentRunStatus> ActiveStatuses =
    [
        AgentRunStatus.Queued,
        AgentRunStatus.Running,
        AgentRunStatus.AwaitingApproval,
    ];

    public Guid TenantId { get; private set; }
    public Guid DealId { get; private set; }

    /// <summary>May not decide on this run.</summary>
    public Guid StartedBy { get; private set; }

    public AgentRunStatus Status { get; private set; }

    /// <summary>A checkpoint only fits the workflow that made it, e.g. dd.v1.</summary>
    public string WorkflowVersion { get; private set; } = null!;

    /// <summary>The deal's figures at the start, as JSON.</summary>
    public string Input { get; private set; } = null!;

    /// <summary>Which worker has the run. Only for people reading the table: the version decides.</summary>
    public string? LeaseOwner { get; private set; }

    /// <summary>After this moment another worker may take over.</summary>
    public DateTimeOffset? LeaseUntil { get; private set; }

    /// <summary>
    /// Goes up with every lease and every status change. The database refuses a save that was based
    /// on an older version, so of two people or workers who act at once, one wins.
    /// </summary>
    public int LeaseVersion { get; private set; }

    /// <summary>Counted by the MCP server, directly in the database.</summary>
    public int ToolCalls { get; private set; }

    /// <summary>The number of the last timeline event. Given out by the database.</summary>
    public int LastSeq { get; private set; }

    /// <summary>For programs, e.g. run_cost_limit. <see cref="Error"/> is for people.</summary>
    public string? ErrorCode { get; private set; }
    public string? Error { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>When it last became Queued: the sweeper looks for runs that wait too long.</summary>
    public DateTimeOffset QueuedAt { get; private set; }

    /// <summary>When a worker first took it.</summary>
    public DateTimeOffset? StartedAt { get; private set; }
    public DateTimeOffset? FinishedAt { get; private set; }

    public bool IsActive => ActiveStatuses.Contains(Status);

    private AgentRun() { } // used by EF Core

    public static AgentRun Queue(
        Guid tenantId,
        Guid dealId,
        Guid startedBy,
        string workflowVersion,
        string input,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (dealId == Guid.Empty)
            throw new ArgumentException("Deal is required.", nameof(dealId));
        if (startedBy == Guid.Empty)
            throw new ArgumentException("Starter is required.", nameof(startedBy));
        ArgumentException.ThrowIfNullOrWhiteSpace(workflowVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(input);

        return new AgentRun
        {
            TenantId = tenantId,
            DealId = dealId,
            StartedBy = startedBy,
            Status = AgentRunStatus.Queued,
            WorkflowVersion = workflowVersion,
            Input = input,
            CreatedAt = now,
            QueuedAt = now,
        };
    }

    // ---- The lease ----

    /// <summary>
    /// Takes the run when it is queued, or when the worker that had it stopped renewing.
    /// </summary>
    /// <returns>The lease, needed for every change below. Null when the run is not free.</returns>
    public int? TryTakeLease(string owner, DateTimeOffset now, TimeSpan duration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);

        var abandoned = Status == AgentRunStatus.Running && LeaseUntil <= now;
        if (Status != AgentRunStatus.Queued && !abandoned)
            return null;

        ChangeStatus(AgentRunStatus.Running);
        LeaseOwner = owner;
        LeaseUntil = now + duration;
        StartedAt ??= now;
        return LeaseVersion;
    }

    /// <summary>"I am still working on it."</summary>
    public void RenewLease(int lease, DateTimeOffset now, TimeSpan duration)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(duration, TimeSpan.Zero);
        EnsureHolds(lease);
        LeaseUntil = now + duration;
    }

    // ---- By the worker that holds the lease ----

    /// <summary>The proposal is saved; now a person has to decide.</summary>
    public void Pause(int lease)
    {
        EnsureHolds(lease);
        ChangeStatus(AgentRunStatus.AwaitingApproval);
    }

    /// <summary>The approved decision was written.</summary>
    public void Complete(int lease, DateTimeOffset now)
    {
        EnsureHolds(lease);
        Finish(AgentRunStatus.Completed, now);
    }

    /// <summary>The proposal was rejected.</summary>
    public void Close(int lease, DateTimeOffset now)
    {
        EnsureHolds(lease);
        Finish(AgentRunStatus.Closed, now);
    }

    public void Fail(int lease, string errorCode, string error, DateTimeOffset now)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(error);
        EnsureHolds(lease);
        Finish(AgentRunStatus.Failed, now);
        ErrorCode = errorCode;
        Error = error;
    }

    // ---- From outside ----

    /// <summary>A person decided (approve, reject or edit): the run goes back in the queue.</summary>
    public void Resume(DateTimeOffset now)
    {
        if (Status != AgentRunStatus.AwaitingApproval)
            throw new DomainException($"Run {Id} is not waiting for a decision; it is {Status}.");
        ChangeStatus(AgentRunStatus.Queued);
        QueuedAt = now;
    }

    /// <summary>
    /// Stops the run. A worker that is busy with it loses its lease. The caller first checks that the
    /// proposal was not approved: from then on the decision may already be written.
    /// </summary>
    public void Cancel(DateTimeOffset now)
    {
        if (!IsActive)
            throw new DomainException($"Run {Id} has already ended; it is {Status}.");
        Finish(AgentRunStatus.Cancelled, now);
    }

    public void Expire(DateTimeOffset now)
    {
        if (Status != AgentRunStatus.AwaitingApproval)
            throw new DomainException($"Run {Id} is not waiting for a decision; it is {Status}.");
        Finish(AgentRunStatus.Expired, now);
    }

    private void EnsureHolds(int lease)
    {
        if (Status != AgentRunStatus.Running || LeaseVersion != lease)
            throw new DomainException($"Lease {lease} on run {Id} is no longer valid.");
    }

    private void Finish(AgentRunStatus status, DateTimeOffset now)
    {
        ChangeStatus(status);
        FinishedAt = now;
    }

    // Every status change ends the current lease.
    private void ChangeStatus(AgentRunStatus status)
    {
        Status = status;
        LeaseVersion++;
        LeaseOwner = null;
        LeaseUntil = null;
    }
}
