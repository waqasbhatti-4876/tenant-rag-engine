using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>
/// The final record of a decision on a deal. Written only by the MCP server, once per approval, and
/// never changed.
/// </summary>
public sealed class DealDecision : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid DealId { get; private set; }
    public Guid RunId { get; private set; }
    public Guid ApprovalId { get; private set; }
    public Proposal Decision { get; private set; }

    /// <summary>Exactly what the reviewer approved.</summary>
    public string Payload { get; private set; } = null!;

    public Guid ApprovedBy { get; private set; }
    public DateTimeOffset ExecutedAt { get; private set; }

    private DealDecision() { } // used by EF Core

    /// <summary>
    /// Checks the approval again instead of trusting whoever asks. The caller still has to check what
    /// is not in these two rows: it is the latest revision, and the reviewer still has the role.
    /// </summary>
    public static DealDecision Record(AgentRun run, Approval approval, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.RunId != run.Id || approval.TenantId != run.TenantId)
            throw new DomainException($"Approval {approval.Id} does not belong to run {run.Id}.");
        if (run.Status != AgentRunStatus.Running)
            throw new DomainException($"Run {run.Id} is {run.Status}: nothing may be written.");
        if (
            approval.Status != ApprovalStatus.Approved
            || approval.DecidedBy is not { } approvedBy
            || approval.DecidedAt is not { } decidedAt
        )
            throw new DomainException($"Approval {approval.Id} is {approval.Status}.");
        // Decided in time is enough: a slow worker must not undo a valid approval.
        if (decidedAt >= approval.ExpiresAt)
            throw new DomainException($"Approval {approval.Id} was decided too late.");
        if (approvedBy == run.StartedBy)
            throw new DomainException($"Run {run.Id} was approved by the person who started it.");

        return new DealDecision
        {
            TenantId = run.TenantId,
            DealId = run.DealId,
            RunId = run.Id,
            ApprovalId = approval.Id,
            Decision = approval.Proposal,
            Payload = approval.Payload,
            ApprovedBy = approvedBy,
            ExecutedAt = now,
        };
    }
}
