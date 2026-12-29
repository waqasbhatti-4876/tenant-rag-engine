namespace TenantRag.Domain.Users;

public enum UserRole
{
    TenantUser,

    /// <summary>May decide on due diligence proposals. Otherwise the same as a TenantUser.</summary>
    TenantReviewer,

    TenantAdmin,
    PlatformAdmin,
}
