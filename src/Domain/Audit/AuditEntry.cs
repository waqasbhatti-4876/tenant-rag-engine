using TenantRag.Domain.Common;

namespace TenantRag.Domain.Audit;

/// <summary>
/// One line in the audit log: who did what, and when. The app can add lines but not change or
/// delete them.
/// </summary>
public sealed class AuditEntry : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }
    public AuditActorType ActorType { get; private set; }

    /// <summary>The user; null for an agent or the system.</summary>
    public Guid? ActorId { get; private set; }

    public AuditAction Action { get; private set; }

    /// <summary>Plain values without foreign keys: the log outlives what it describes.</summary>
    public Guid? DealId { get; private set; }
    public Guid? RunId { get; private set; }
    public Guid? ApprovalId { get; private set; }

    /// <summary>Values before and after, as JSON. Never text from a document.</summary>
    public string? Data { get; private set; }

    private AuditEntry() { } // used by EF Core

    public static AuditEntry Create(
        Guid tenantId,
        AuditActorType actorType,
        Guid? actorId,
        AuditAction action,
        DateTimeOffset now,
        Guid? dealId = null,
        Guid? runId = null,
        Guid? approvalId = null,
        string? data = null
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (actorId == Guid.Empty)
            throw new ArgumentException("An empty ID is not a user.", nameof(actorId));
        if ((actorType == AuditActorType.User) != actorId.HasValue)
            throw new ArgumentException("A user, and only a user, has an ID.", nameof(actorId));

        return new AuditEntry
        {
            TenantId = tenantId,
            OccurredAt = now,
            ActorType = actorType,
            ActorId = actorId,
            Action = action,
            DealId = dealId,
            RunId = runId,
            ApprovalId = approvalId,
            Data = data,
        };
    }
}
