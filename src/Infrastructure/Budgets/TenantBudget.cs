using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Budgets;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Budgets;

/// <summary>
/// The sum of this month's llm_calls, against the tenant's budget. The tenant filter and RLS limit both
/// queries to the current tenant; the (tenant_id, created_at) index keeps the sum fast.
/// </summary>
public sealed class TenantBudget(AppDbContext db, TimeProvider timeProvider) : ITenantBudget
{
    public async Task<BudgetStatus> GetAsync(CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var monthStart = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);

        var budget = await db
            .Tenants.Select(t => t.MonthlyBudgetUsd)
            .SingleAsync(cancellationToken);
        var spent = await db
            .LlmCalls.Where(c => c.CreatedAt >= monthStart)
            .SumAsync(c => c.CostUsd, cancellationToken);

        return new BudgetStatus(spent, budget);
    }
}
