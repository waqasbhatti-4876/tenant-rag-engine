namespace TenantRag.Domain.Agents;

public enum ApprovalStatus
{
    Pending,
    Approved,
    Rejected,

    /// <summary>The reviewer changed figures: a new revision gets its own approval.</summary>
    Edited,

    /// <summary>Nobody decided in time.</summary>
    Expired,

    /// <summary>The run was cancelled.</summary>
    Cancelled,
}
