namespace TenantRag.Domain.Agents;

/// <summary>Why a decision was not accepted.</summary>
public enum ApprovalRefusal
{
    /// <summary>The reviewer started this run: someone else has to decide.</summary>
    OwnRun,

    /// <summary>Already decided, replaced or cancelled.</summary>
    Closed,

    Expired,
    ReasonRequired,
    TooManyEdits,
}

/// <summary>A reviewer's decision breaks a rule. The API turns the reason into an error code.</summary>
public sealed class ApprovalRefusedException(ApprovalRefusal refusal)
    : Exception($"The decision was refused: {refusal}.")
{
    public ApprovalRefusal Refusal { get; } = refusal;
}
