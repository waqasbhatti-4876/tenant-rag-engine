using System.Security.Claims;
using TenantRag.Domain.Users;

namespace TenantRag.Application.Agents;

/// <summary>
/// For whom and for what a tool is called. It comes from the run token, never from the model: that is
/// why no tool has a parameter for the tenant, the run or the deal.
/// </summary>
/// <param name="UserId">Who started the run; for execute_decision the reviewer.</param>
public sealed record RunIdentity(
    Guid TenantId,
    Guid RunId,
    Guid DealId,
    Guid UserId,
    UserRole Role,
    string Agent
)
{
    /// <returns>Null when something is missing or unreadable: never guess.</returns>
    public static RunIdentity? From(ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);

        return
            Id(RunClaimTypes.TenantId) is { } tenantId
            && Id(RunClaimTypes.RunId) is { } runId
            && Id(RunClaimTypes.DealId) is { } dealId
            && Id(RunClaimTypes.UserId) is { } userId
            && Enum.TryParse<UserRole>(Text(RunClaimTypes.Role), out var role)
            && Enum.IsDefined(role)
            && Text(RunClaimTypes.Agent) is { Length: > 0 } agent
            ? new RunIdentity(tenantId, runId, dealId, userId, role, agent)
            : null;

        string? Text(string type) => principal.FindFirst(type)?.Value;
        Guid? Id(string type) =>
            Guid.TryParse(Text(type), out var id) && id != Guid.Empty ? id : null;
    }
}

/// <summary>The claim names inside a run token.</summary>
public static class RunClaimTypes
{
    public const string UserId = "sub";
    public const string Role = "role";
    public const string TenantId = "tenant_id";
    public const string RunId = "run_id";
    public const string DealId = "deal_id";
    public const string Agent = "agent";

    /// <summary>One claim for each tool that may be called.</summary>
    public const string Tools = "tools";
}
