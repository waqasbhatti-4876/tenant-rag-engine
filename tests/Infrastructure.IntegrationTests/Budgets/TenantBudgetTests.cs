using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Budgets;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Budgets;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Budgets;

public sealed class TenantBudgetTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    // The last second of March, in UTC.
    private static readonly DateTimeOffset Now = new(2026, 3, 31, 23, 59, 59, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Only_this_months_calls_of_this_tenant_count()
    {
        var acme = NewTenant("Acme", budget: 25m);
        var globex = NewTenant("Globex", budget: 25m);
        await SeedAsync(
            acme,
            globex,
            Call(acme, 1.00m, new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero)), // first moment of March
            Call(acme, 2.00m, Now.AddSeconds(-1)),
            Call(acme, 4.00m, new DateTimeOffset(2026, 2, 28, 23, 59, 59, TimeSpan.Zero)), // February
            Call(globex, 8.00m, Now.AddDays(-5)) // another tenant
        );

        var status = await GetAsAsync(acme.Id);

        Assert.Equal((3.00m, 25m), (status.SpentUsd, status.BudgetUsd));
    }

    [Fact]
    public async Task A_tenant_without_calls_has_spent_nothing()
    {
        var tenant = NewTenant("Initech", budget: 10m);
        await SeedAsync(tenant);

        var status = await GetAsAsync(tenant.Id);

        Assert.Equal((0m, 10m), (status.SpentUsd, status.BudgetUsd));
        Assert.False(status.IsUsedUp);
    }

    private async Task<BudgetStatus> GetAsAsync(Guid tenantId)
    {
        await using var scope = db.CreateScope(tenantId);
        var budget = new TenantBudget(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            new FixedClock(Now)
        );
        return await budget.GetAsync(Ct);
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(entities);
        await migrator.SaveChangesAsync(Ct);
    }

    private static Tenant NewTenant(string name, decimal budget) =>
        Tenant.Create(name, $"{name.ToLowerInvariant()}-{Guid.CreateVersion7():N}", budget, Now);

    private static LlmCall Call(Tenant tenant, decimal costUsd, DateTimeOffset at) =>
        LlmCall.Create(tenant.Id, LlmPurpose.Answer, "sonnet", 900, 60, costUsd, 1500, at);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }
}
