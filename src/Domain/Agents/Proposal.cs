namespace TenantRag.Domain.Agents;

/// <summary>What a run proposes. A person decides.</summary>
public enum Proposal
{
    ApproveLoan,
    ReferToCommittee,
    Decline,
}
