namespace TenantRag.Domain.Users;

/// <summary>What a role may do, in one place: the Api and the MCP server both ask here.</summary>
public static class UserRoleRules
{
    /// <summary>May decide on due diligence proposals. Never on a run they started themselves.</summary>
    public static bool MayDecide(this UserRole role) =>
        role is UserRole.TenantReviewer or UserRole.TenantAdmin or UserRole.PlatformAdmin;
}
