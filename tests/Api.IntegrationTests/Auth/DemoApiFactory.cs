using Microsoft.AspNetCore.Hosting;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;

namespace TenantRag.Api.IntegrationTests.Auth;

/// <summary>
/// The Api with the demo on: tenant "demo-a" has its demo user; "demo-b" is configured, but its
/// user does not exist (a mistake in the settings).
/// </summary>
public sealed class DemoApiFactory : ApiFactory
{
    public const string UserEmail = "demo@tenant-a.test";
    public const string TenantName = "Tenant A";

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();

        var now = DateTimeOffset.UtcNow;
        var tenant = Tenant.Create(TenantName, "demo-a", 10m, now);
        var user = User.Create(
            tenant.Id,
            UserEmail,
            new PasswordHasher().Hash(Guid.NewGuid().ToString()), // nobody knows it
            "Demo user",
            UserRole.TenantAdmin,
            now
        );
        await SeedAsync(tenant, user);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.UseSetting("Demo:Enabled", "true");
        builder.UseSetting("Demo:Accounts:0:TenantSlug", "demo-a");
        builder.UseSetting("Demo:Accounts:0:Email", UserEmail);
        builder.UseSetting("Demo:Accounts:0:Label", "Tenant A (Testing)");
        builder.UseSetting("Demo:Accounts:1:TenantSlug", "demo-b");
        builder.UseSetting("Demo:Accounts:1:Email", "nobody@tenant-b.test");
        builder.UseSetting("Demo:Accounts:1:Label", "Tenant B (Testing)");
    }
}
