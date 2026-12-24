namespace TenantRag.Application.Auth;

public interface IAuthService
{
    /// <summary>Checks email + password. Null = login refused (wrong email, wrong password or locked out).</summary>
    Task<AuthenticatedUser?> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken
    );

    /// <summary>
    /// A demo account, found by email in any tenant, without a password (05 §3). Only for the
    /// accounts the Api's demo settings name: the caller decides that, not the visitor.
    /// </summary>
    Task<AuthenticatedUser?> FindDemoUserAsync(string email, CancellationToken cancellationToken);

    /// <summary>The signed-in user of the current tenant, or null if not found.</summary>
    Task<AuthenticatedUser?> GetUserAsync(Guid userId, CancellationToken cancellationToken);
}

public sealed record AuthenticatedUser(
    Guid Id,
    string Email,
    string DisplayName,
    string Role,
    Guid TenantId,
    string TenantName
);
