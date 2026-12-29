namespace TenantRag.Domain.Audit;

public enum AuditAction
{
    RunStarted,
    RunCancelled,
    RunFailed,
    ApprovalRequested,
    ApprovalExpired,
    ProposalApproved,
    ProposalRejected,
    FiguresEdited,
    DecisionExecuted,

    /// <summary>A tool was called without the right to use it.</summary>
    ToolDenied,
}
