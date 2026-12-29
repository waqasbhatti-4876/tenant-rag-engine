using TenantRag.Domain.Common;

namespace TenantRag.Domain.Agents;

/// <summary>One line on the timeline of a run. Never changed after it was written.</summary>
public sealed class AgentEvent : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid RunId { get; private set; }

    /// <summary>1, 2, 3… within the run. A browser that lost its connection asks for what came after.</summary>
    public int Seq { get; private set; }

    /// <summary>Null for events of the run itself, like Paused.</summary>
    public string? StepKey { get; private set; }

    public AgentEventType Type { get; private set; }
    public string Title { get; private set; } = null!;

    /// <summary>Details as JSON, e.g. what a tool was asked.</summary>
    public string? Data { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }

    private AgentEvent() { } // used by EF Core

    public static AgentEvent Create(
        Guid tenantId,
        Guid runId,
        int seq,
        string? stepKey,
        AgentEventType type,
        string title,
        string? data,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (runId == Guid.Empty)
            throw new ArgumentException("Run is required.", nameof(runId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seq);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        return new AgentEvent
        {
            TenantId = tenantId,
            RunId = runId,
            Seq = seq,
            StepKey = stepKey,
            Type = type,
            Title = title,
            Data = data,
            CreatedAt = now,
        };
    }
}
