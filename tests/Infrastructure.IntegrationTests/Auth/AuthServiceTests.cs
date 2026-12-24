using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Auth;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Auth;

/// <summary>
/// Login against the real database. Here and not through HTTP: the login rate limit (5 a minute)
/// stops a test long before the 10 failures that lock an account.
/// </summary>
public sealed class AuthServiceTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private const string Password = "Correct-Horse-42";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_account_locks_after_too_many_failures_even_with_the_right_password()
    {
        var user = await SeedUserAsync();
        var started = DateTimeOffset.UtcNow;

        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
            Assert.Null(await LoginAsync(user.Email, "wrong-password"));

        Assert.Null(await LoginAsync(user.Email, Password));

        // Locked for 15 minutes, saved in the database (so it holds across Api restarts).
        var lockedUntil = (await SavedAsync(user)).LockoutUntil;
        Assert.NotNull(lockedUntil);
        Assert.InRange(
            lockedUntil.Value,
            started + AuthService.LockoutDuration,
            DateTimeOffset.UtcNow + AuthService.LockoutDuration
        );
    }

    [Fact]
    public async Task The_right_password_signs_in_and_resets_the_failures()
    {
        var user = await SeedUserAsync();
        await LoginAsync(user.Email, "wrong-password");

        var signedIn = await LoginAsync(user.Email.ToUpperInvariant(), Password);

        Assert.Equal(user.Id, signedIn!.Id);
        Assert.Equal(0, (await SavedAsync(user)).FailedLoginCount);
    }

    [Fact]
    public async Task A_demo_account_is_found_without_a_password_even_when_locked_out()
    {
        var user = await SeedUserAsync();
        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
            await LoginAsync(user.Email, "wrong-password");

        await using var scope = db.CreateScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var demoUser = await auth.FindDemoUserAsync(user.Email, Ct);

        Assert.Equal(user.Id, demoUser!.Id);
        Assert.Equal("Acme", demoUser.TenantName);
        Assert.Null(await auth.FindDemoUserAsync("nobody@acme.test", Ct));
    }

    /// <summary>A scope per attempt, as each login is its own request.</summary>
    private async Task<AuthenticatedUser?> LoginAsync(string email, string password)
    {
        await using var scope = db.CreateScope();
        return await scope
            .ServiceProvider.GetRequiredService<IAuthService>()
            .LoginAsync(email, password, Ct);
    }

    /// <summary>The user as stored. The migrator has no tenant, so EF's tenant filter is switched off.</summary>
    private async Task<User> SavedAsync(User user)
    {
        await using var migrator = db.CreateMigrationContext();
        return await migrator.Users.IgnoreQueryFilters().SingleAsync(u => u.Id == user.Id, Ct);
    }

    private async Task<User> SeedUserAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, now);
        var user = User.Create(
            tenant.Id,
            $"user-{Guid.CreateVersion7():N}@acme.test",
            new PasswordHasher().Hash(Password),
            "Alice",
            UserRole.TenantUser,
            now
        );

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(tenant, user);
        await migrator.SaveChangesAsync(Ct);
        return user;
    }
}
