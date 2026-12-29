using TenantRag.Domain.Common;

namespace TenantRag.Infrastructure.Agents;

/// <summary>
/// The saved state of a workflow, written by Agent Framework after each round of steps. Not in the
/// Domain: it only means something to the framework.
/// </summary>
public sealed class WorkflowCheckpoint : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }

    /// <summary>For the framework this is the session ID.</summary>
    public Guid RunId { get; private set; }

    /// <summary>Given out by the database. The highest one of a run is the one to resume.</summary>
    public long Ordinal { get; private set; }

    public Guid? ParentId { get; private set; }

    /// <summary>JSON exactly as the framework wrote it. Contains quotes from documents.</summary>
    public string State { get; private set; } = null!;

    public DateTimeOffset CreatedAt { get; private set; }

    private WorkflowCheckpoint() { } // used by EF Core

    public static WorkflowCheckpoint Create(
        Guid tenantId,
        Guid runId,
        Guid? parentId,
        string state,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));
        ArgumentException.ThrowIfNullOrWhiteSpace(state);

        return new WorkflowCheckpoint
        {
            TenantId = tenantId,
            RunId = runId,
            ParentId = parentId,
            State = state,
            CreatedAt = now,
        };
    }
}
