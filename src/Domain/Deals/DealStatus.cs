namespace TenantRag.Domain.Deals;

public enum DealStatus
{
    /// <summary>The figures can be changed, and a run can start.</summary>
    Draft,

    /// <summary>A run is active: the figures are fixed until it ends.</summary>
    InReview,

    /// <summary>A person approved a decision and it was written. Final.</summary>
    Decided,
}
