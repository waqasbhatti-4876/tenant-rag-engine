namespace TenantRag.Domain.Agents;

/// <summary>Queued, Running, AwaitingApproval, Queued, Running, Completed: the normal way (01 §5).</summary>
public enum AgentRunStatus
{
    /// <summary>Waiting for a worker: at the start, and again after a person decided.</summary>
    Queued,

    /// <summary>A worker holds the lease.</summary>
    Running,

    /// <summary>Paused. No worker is busy with it.</summary>
    AwaitingApproval,

    /// <summary>The approved decision was written.</summary>
    Completed,

    /// <summary>The reviewer rejected the proposal: nothing was written.</summary>
    Closed,

    Failed,
    Cancelled,

    /// <summary>Nobody decided in time, so the figures are out of date.</summary>
    Expired,
}
