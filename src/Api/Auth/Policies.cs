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
}
