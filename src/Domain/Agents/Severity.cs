namespace TenantRag.Domain.Agents;

/// <summary>How bad a finding is, from low to high. Set by C#, never by a model.</summary>
public enum Severity
{
    Info,
    Medium,
    High,
    Critical,
}
