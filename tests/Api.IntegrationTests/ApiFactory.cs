using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Api.IntegrationTests;

/// <summary>The real Api, running in memory, connected to a throwaway Postgres.</summary>
public sealed class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string Password = "Correct-Horse-42";

    private readonly PostgresFixture _database = new();

    public async ValueTask InitializeAsync() => await _database.InitializeAsync();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:App", _database.AppUserConnectionString);
        builder.UseSetting("Jwt:SigningKey","integration-test-signing-key-0123456789abcdef");
    }

    /// <summary>Creates a tenant with one user (password = <see cref="Password"/>) and returns both.</summary>
    public async Task<(Tenant Tenant, User User)> SeedUserAsync(UserRole role = UserRole.TenantUser)
    {
        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create("Tenant " + Guid.CreateVersion7().ToString("N")[..8], $"t-{Guid.CreateVersion7():N}", 10m, now);
        var user = User.Create(tenant.Id, $"user-{Guid.CreateVersion7():N}@test.demo", new PasswordHasher().Hash(Password), "Test User", role, now);

        await using var migrator = _database.CreateMigrationContext();
        migrator.AddRange(tenant, user);
        await migrator.SaveChangesAsync();
        return (tenant, user);
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _database.DisposeAsync();
    }
}