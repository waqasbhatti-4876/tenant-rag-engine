namespace TenantRag.Api.Auth;

/// <summary>The claim names inside our JWT (short, standard where a standard exists).</summary>
public static class TenantClaimTypes
{
    public const string UserId = "sub";
    public const string TenantId = "tenant_id";
    public const string Role = "role";
    public const string Email = "email";
    public const string Name = "name";
}
