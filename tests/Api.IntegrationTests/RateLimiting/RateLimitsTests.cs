using Microsoft.Extensions.Options;
using TenantRag.Api.RateLimiting;

namespace TenantRag.Api.IntegrationTests.RateLimiting;

/// <summary>The limits themselves, without a server. The defaults are the numbers of 07 §7 and 08 T6.</summary>
public sealed class RateLimitsTests : IDisposable
{
    private readonly RateLimits _limits = new(Options.Create(new RateLimitOptions()));
    private readonly Guid _tenant = Guid.CreateVersion7();

    [Fact]
    public void A_user_gets_10_questions_a_minute_without_using_up_a_colleagues()
    {
        var alice = Guid.CreateVersion7();
        var bob = Guid.CreateVersion7();

        for (var i = 0; i < 10; i++)
            Assert.True(_limits.TryAsk(_tenant, alice));

        Assert.False(_limits.TryAsk(_tenant, alice));
        Assert.True(_limits.TryAsk(_tenant, bob));
    }

    [Fact]
    public void A_tenant_gets_60_questions_a_minute_across_its_users()
    {
        for (var user = 0; user < 6; user++)
        {
            var id = Guid.CreateVersion7();
            for (var i = 0; i < 10; i++)
                Assert.True(_limits.TryAsk(_tenant, id));
        }

        Assert.False(_limits.TryAsk(_tenant, Guid.CreateVersion7()));
        Assert.True(_limits.TryAsk(Guid.CreateVersion7(), Guid.CreateVersion7())); // another tenant
    }

    [Fact]
    public void A_user_over_the_limit_does_not_use_up_the_tenants_questions()
    {
        var spammer = Guid.CreateVersion7();
        for (var i = 0; i < 100; i++)
            _limits.TryAsk(_tenant, spammer);

        // 10 of the spammer's questions counted for the tenant, so 50 are left for the others.
        for (var user = 0; user < 5; user++)
        {
            var id = Guid.CreateVersion7();
            for (var i = 0; i < 10; i++)
                Assert.True(_limits.TryAsk(_tenant, id));
        }

        Assert.False(_limits.TryAsk(_tenant, Guid.CreateVersion7()));
    }

    [Fact]
    public void Logins_are_counted_per_email_and_ip_address()
    {
        for (var i = 0; i < 5; i++)
            Assert.True(_limits.TryLogin("10.0.0.1", "alice@acme.test"));

        Assert.False(_limits.TryLogin("10.0.0.1", " ALICE@acme.test")); // same email
        Assert.True(_limits.TryLogin("10.0.0.1", "bob@acme.test"));
        Assert.True(_limits.TryLogin("10.0.0.2", "alice@acme.test"));
    }

    [Fact]
    public void Demo_logins_are_counted_per_address_apart_from_password_logins()
    {
        for (var i = 0; i < 5; i++)
            Assert.True(_limits.TryDemoLogin("10.0.0.1"));

        Assert.False(_limits.TryDemoLogin("10.0.0.1"));
        Assert.True(_limits.TryDemoLogin("10.0.0.2"));
        Assert.True(_limits.TryLogin("10.0.0.1", "alice@acme.test"));
    }

    public void Dispose() => _limits.Dispose();
}
