namespace TenantRag.Domain.Agents;

/// <summary>The result of one check. In order: the highest counts when there are several.</summary>
public enum CheckOutcome
{
    Pass,

    /// <summary>No proof either way: an open item for the reviewer, never a pass.</summary>
    NotEvidenced,

    Fail,
}
