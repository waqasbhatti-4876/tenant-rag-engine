using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>
/// A proposal that waits for a person. It can be decided once. What will be written is fixed when
/// the approval is made, so nobody can approve something else than what they saw.
/// </summary>
public sealed class Approval : Entity, ITenantOwned
{
    public const int MaxEdits = 3;

    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }

    /// <summary>1, then one more after every edit. Unique per run.</summary>
    public int Revision { get; private set; }

    public Proposal Proposal { get; private set; }

    /// <summary>The highest severity among the findings.</summary>
    public Severity RiskLevel { get; private set; }

    /// <summary>Everything that is written when this is approved, as JSON. Never changes.</summary>
    public string Payload { get; private set; } = null!;

    public ApprovalStatus Status { get; private set; }
    public Guid? DecidedBy { get; private set; }
    public DateTimeOffset? DecidedAt { get; private set; }
    public string? Reason { get; private set; }

    /// <summary>The figures a reviewer changed, old and new, as JSON.</summary>
    public string? Edits { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    /// <summary>From this moment nobody can decide any more.</summary>
    public DateTimeOffset ExpiresAt { get; private set; }

    private Approval() { } // used by EF Core

    public static Approval Request(
        Guid tenantId,
        Guid runId,
        int revision,
        Proposal proposal,
        Severity riskLevel,
        string payload,
        DateTimeOffset now,
        DateTimeOffset expiresAt
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(revision);
        ArgumentException.ThrowIfNullOrWhiteSpace(payload);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(expiresAt, now);

        return new Approval
        {
            TenantId = tenantId,
            RunId = runId,
            Revision = revision,
            Proposal = proposal,
            RiskLevel = riskLevel,
            Payload = payload,
            Status = ApprovalStatus.Pending,
            CreatedAt = now,
            ExpiresAt = expiresAt,
        };
    }

    // ---- By a reviewer. The caller has already checked the role. ----

    public void Approve(AgentRun run, Guid reviewerId, string? reason, DateTimeOffset now)
    {
        EnsureCanDecide(run, reviewerId, now);
        if (RiskLevel >= Severity.High)
            EnsureReason(reason);
        Decide(ApprovalStatus.Approved, reviewerId, reason, now);
    }

    /// <summary>Refuses the proposal, not the loan: declining a loan is an approved Decline.</summary>
    public void Reject(AgentRun run, Guid reviewerId, string? reason, DateTimeOffset now)
    {
        EnsureCanDecide(run, reviewerId, now);
        EnsureReason(reason);
        Decide(ApprovalStatus.Rejected, reviewerId, reason, now);
    }

    /// <param name="edits">The changed figures, old and new, as JSON.</param>
    public void Edit(
        AgentRun run,
        Guid reviewerId,
        string edits,
        string? reason,
        DateTimeOffset now
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(edits);
        EnsureCanDecide(run, reviewerId, now);
        if (Revision > MaxEdits) // revision 4 is what the third edit led to
            throw new ApprovalRefusedException(ApprovalRefusal.TooManyEdits);
        Decide(ApprovalStatus.Edited, reviewerId, reason, now);
        Edits = edits;
    }

    // ---- By the system ----

    public void Expire(DateTimeOffset now)
    {
        if (now < ExpiresAt)
            throw new DomainException($"Approval {Id} is open until {ExpiresAt:O}.");
        End(ApprovalStatus.Expired);
    }

    /// <summary>Its run was cancelled.</summary>
    public void Cancel() => End(ApprovalStatus.Cancelled);

    private void EnsureCanDecide(AgentRun run, Guid reviewerId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(run);
        if (run.Id != RunId)
            throw new ArgumentException("This is not the run of the approval.", nameof(run));
        if (reviewerId == Guid.Empty)
            throw new ArgumentException("Reviewer is required.", nameof(reviewerId));

        if (reviewerId == run.StartedBy)
            throw new ApprovalRefusedException(ApprovalRefusal.OwnRun);
        if (Status == ApprovalStatus.Expired)
            throw new ApprovalRefusedException(ApprovalRefusal.Expired);
        if (Status != ApprovalStatus.Pending)
            throw new ApprovalRefusedException(ApprovalRefusal.Closed);
        if (now >= ExpiresAt) // the job that marks it Expired may not have run yet
            throw new ApprovalRefusedException(ApprovalRefusal.Expired);
    }

    private static void EnsureReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new ApprovalRefusedException(ApprovalRefusal.ReasonRequired);
    }

    private void Decide(ApprovalStatus status, Guid reviewerId, string? reason, DateTimeOffset now)
    {
        Status = status;
        DecidedBy = reviewerId;
        DecidedAt = now;
        Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
    }

    private void End(ApprovalStatus status)
    {
        if (Status != ApprovalStatus.Pending)
            throw new DomainException($"Approval {Id} is already {Status}.");
        Status = status;
    }
}
