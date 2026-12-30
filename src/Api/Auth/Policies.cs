using TenantRag.Domain.Users;

namespace TenantRag.Api.Auth;

/// <summary>Authorization policies by role (05-api-contracts.md §2).</summary>
public static class Policies
{
    /// <summary>Delete, retry, usage: tenant admins (and the platform admin, in their own tenant).</summary>
    public const string TenantAdmin = nameof(TenantAdmin);

    public static readonly string[] TenantAdminRoles =
    [
        nameof(UserRole.TenantAdmin),
        nameof(UserRole.PlatformAdmin),
    ];

    /// <summary>Decide on a due diligence proposal (POC 2, 04 §1). Never on a run they started.</summary>
    public const string Reviewer = nameof(Reviewer);

    public static readonly string[] ReviewerRoles =
    [
        .. Enum.GetValues<UserRole>()
            .Where(role => role.MayDecide())
            .Select(role => role.ToString()),
    ];
}
