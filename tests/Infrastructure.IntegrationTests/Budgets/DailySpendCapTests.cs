using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Budgets;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Budgets;

public sealed class DailySpendCapTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    // A day far from the other tests' calls, which share the database: the cap counts every tenant.
    private static readonly DateTimeOffset Now = new(2090, 6, 15, 18, 30, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Todays_calls_of_every_tenant_count_though_RLS_hides_the_others()
    {
        var acme = NewTenant("Acme");
        var globex = NewTenant("Globex");
        await SeedAsync(
            acme,
            globex,
            Call(acme, 1.00m, new DateTimeOffset(2090, 6, 15, 0, 0, 0, TimeSpan.Zero)), // first moment of the day
            Call(globex, 1.50m, Now.AddMinutes(-1)), // another tenant
            Call(acme, 4.00m, new DateTimeOffset(2090, 6, 14, 23, 59, 59, TimeSpan.Zero)), // yesterday
            Call(globex, 8.00m, Now.AddMinutes(-1), ownKey: true) // paid with its own key
        );

        Assert.True(await IsReachedAsync(acme.Id, cap: 2.50m));
        Assert.False(await IsReachedAsync(acme.Id, cap: 2.51m));
    }

    [Fact]
    public async Task A_tenant_that_pays_for_itself_is_never_stopped()
    {
        var tenant = NewTenant("Hooli");
        await SeedAsync(tenant);

        Assert.True(await IsReachedAsync(tenant.Id, cap: 0m));
        Assert.False(await IsReachedAsync(tenant.Id, cap: 0m, paysForItself: true));
    }

    [Fact]
    public async Task Without_a_cap_nothing_is_refused()
    {
        var tenant = NewTenant("Initech");
        await SeedAsync(tenant);

        // Any spending would do; none is seeded, so the other test's day stays as it is.
        Assert.False(await IsReachedAsync(tenant.Id, cap: null));
    }

    private async Task<bool> IsReachedAsync(Guid tenantId, decimal? cap, bool paysForItself = false)
    {
        await using var scope = db.CreateScope(tenantId); // as app_user, under RLS
        var spendCap = new DailySpendCap(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            new FakeKeys(paysForItself),
            new FixedClock(Now),
            Options.Create(new SpendCapOptions { DailySpendCapUsd = cap })
        );
        return await spendCap.IsReachedAsync(Ct);
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(entities);
        await migrator.SaveChangesAsync(Ct);
    }

    private static Tenant NewTenant(string name) =>
        Tenant.Create(name, $"{name.ToLowerInvariant()}-{Guid.CreateVersion7():N}", 25m, Now);

    private static LlmCall Call(
        Tenant tenant,
        decimal costUsd,
        DateTimeOffset at,
        bool ownKey = false
    ) =>
        LlmCall.Create(
            tenant.Id,
            LlmPurpose.Answer,
            "sonnet",
            900,
            60,
            costUsd,
            1500,
            at,
            ownKey: ownKey
        );

    private sealed class FakeKeys(bool paysForItself) : IAiKeys
    {
        public IReadOnlyList<AiProvider> MissingSharedKeys => [];

        public Task<AiKey> GetAsync(AiProvider provider, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> PaysForItselfAsync(CancellationToken cancellationToken) =>
            Task.FromResult(paysForItself);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }
}
