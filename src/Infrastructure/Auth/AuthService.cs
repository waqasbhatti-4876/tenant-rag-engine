using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Auth;
using TenantRag.Application.Tenancy;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Auth;

public sealed class AuthService(
    AppDbContext db,
    TenantContext tenantContext,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider,
    ILogger<AuthService> logger
) : IAuthService
{
    // 08-security-and-tenancy.md, T6
    public const int MaxFailedAttempts = 10;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    // Verified when the email is unknown, so "unknown email" takes as long as "wrong password".
    private static readonly string DummyHash = new PasswordHasher().Hash(Guid.NewGuid().ToString());

    public async Task<AuthenticatedUser?> LoginAsync(
        string email,
        string password,
        CancellationToken cancellationToken
    )
    {
        // 1. Find the user across all tenants (the only cross-tenant read, via the SECURITY DEFINER function).
        var row = await db
            .Database.SqlQuery<AuthUserRow>($"SELECT id, tenant_id FROM auth_find_user({email})")
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            passwordHasher.Verify(DummyHash, password);
            logger.LogInformation("Login refused: unknown email");
            return null;
        }

        // 2. From here on, act as that user's tenant: RLS and the EF filters now apply.
        tenantContext.SetTenant(row.TenantId);
        var user = await db.Users.SingleAsync(u => u.Id == row.Id, cancellationToken);
        var now = timeProvider.GetUtcNow();

        if (user.IsLockedOut(now))
        {
            logger.LogWarning(
                "Login refused: user {UserId} is locked out until {LockedoutUntil}",
                user.Id,
                user.LockoutUntil
            );
            return null;
        }

        // 3. Check the password and update the counters.
        if (!passwordHasher.Verify(user.PasswordHash, password))
        {
            user.RecordFailedLogin(now, MaxFailedAttempts, LockoutDuration);
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Login refused: wrong password for user {UserId}", user.Id);
            return null;
        }

        user.RecordSuccessfulLogin();
        await db.SaveChangesAsync(cancellationToken);

        var tenant = await db.Tenants.SingleAsync(cancellationToken);
        return new AuthenticatedUser(
            user.Id,
            user.Email,
            user.DisplayName,
            user.Role.ToString(),
            tenant.Id,
            tenant.Name
        );
    }

    public async Task<AuthenticatedUser?> GetUserAsync(
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        // Both queries are tenant-filtered: a user id from another tenant simply returns null.
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
            return null;

        var tenant = await db.Tenants.SingleAsync(cancellationToken);
        return new AuthenticatedUser(
            user.Id,
            user.Email,
            user.DisplayName,
            user.Role.ToString(),
            tenant.Id,
            tenant.Name
        );
    }

    private sealed record AuthUserRow(Guid Id, Guid TenantId);
}
