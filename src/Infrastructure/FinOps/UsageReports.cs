using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TenantRag.Application.Budgets;
using TenantRag.Application.Usage;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Llm;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.FinOps;

/// <summary>
/// The tenant's llm_calls of the report's days, added up by Postgres per day, purpose and model (a
/// few hundred rows at most), then split up here. The tenant filter and RLS limit every query to
/// the current tenant; the (tenant_id, created_at) index finds the days.
/// </summary>
public sealed class UsageReports(
    AppDbContext db,
    ITenantBudget budget,
    IOptions<PricingOptions> pricing
) : IUsageReports
{
    public async Task<UsageReport> GetAsync(
        DateOnly from,
        DateOnly to,
        CancellationToken cancellationToken
    )
    {
        var start = StartOf(from);
        var end = StartOf(to.AddDays(1));
        var calls = db.LlmCalls.Where(c => c.CreatedAt >= start && c.CreatedAt < end);

        var groups = await calls
            .GroupBy(c => new
            {
                Day = DateOnly.FromDateTime(c.CreatedAt.UtcDateTime),
                c.Purpose,
                c.Model,
            })
            .Select(g => new CallGroup(
                g.Key.Day,
                g.Key.Purpose,
                g.Key.Model,
                g.Count(),
                g.Sum(c => (long)c.InputTokens),
                g.Sum(c => (long)c.OutputTokens),
                g.Sum(c => (long)c.CacheReadTokens),
                g.Sum(c => (long)c.CacheWriteTokens),
                g.Sum(c => c.CostUsd)
            ))
            .ToListAsync(cancellationToken);

        // Everything one answer cost: its plan, its embedding and the answer itself.
        var questionCosts = await calls
            .Where(c => c.MessageId != null)
            .GroupBy(c => c.MessageId)
            .Select(g => g.Sum(c => c.CostUsd))
            .ToListAsync(cancellationToken);

        var spending = await budget.GetAsync(cancellationToken);
        var models = Models(groups);

        return new UsageReport(
            from,
            to,
            new UsageBudget(
                spending.SpentUsd,
                spending.BudgetUsd,
                Math.Round(spending.UsedShare, 4),
                spending.Level
            ),
            Totals(groups, models, questionCosts),
            Days(groups),
            Purposes(groups),
            models
        );
    }

    private static DateTimeOffset StartOf(DateOnly day) =>
        new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    private static List<DailyCost> Days(List<CallGroup> groups) =>
        [
            .. groups
                .GroupBy(g => (g.Day, g.Purpose))
                .Select(day => new DailyCost(day.Key.Day, day.Key.Purpose, day.Sum(g => g.CostUsd)))
                .OrderBy(d => d.Day)
                .ThenBy(d => d.Purpose),
        ];

    private static List<PurposeUsage> Purposes(List<CallGroup> groups) =>
        [
            .. groups
                .GroupBy(g => g.Purpose)
                .Select(purpose => new PurposeUsage(
                    purpose.Key,
                    purpose.Sum(g => g.Calls),
                    purpose.Sum(g => g.InputTokens),
                    purpose.Sum(g => g.OutputTokens),
                    purpose.Sum(g => g.CostUsd)
                ))
                .OrderByDescending(p => p.CostUsd)
                .ThenBy(p => p.Purpose),
        ];

    private List<ModelUsage> Models(List<CallGroup> groups) =>
        [
            .. groups
                .GroupBy(g => g.Model)
                .Select(model =>
                {
                    var cacheRead = model.Sum(g => g.CacheReadTokens);
                    var cacheWrite = model.Sum(g => g.CacheWriteTokens);
                    return new ModelUsage(
                        model.Key,
                        model.Sum(g => g.Calls),
                        model.Sum(g => g.InputTokens),
                        model.Sum(g => g.OutputTokens),
                        cacheRead,
                        cacheWrite,
                        model.Sum(g => g.CostUsd),
                        CacheSavings(model.Key, cacheRead, cacheWrite)
                    );
                })
                .OrderByDescending(m => m.CostUsd)
                .ThenBy(m => m.Model, StringComparer.Ordinal),
        ];

    /// <summary>
    /// Read from the cache, a token costs less than the input price; written to it, a little more.
    /// A model without a price (no longer in the table) saved nothing that can be known.
    /// </summary>
    private decimal CacheSavings(string model, long cacheRead, long cacheWrite)
    {
        if (!pricing.Value.Models.TryGetValue(model, out var price))
        {
            return 0;
        }

        return (
                cacheRead * (price.Input - price.CacheRead)
                + cacheWrite * (price.Input - price.CacheWrite)
            ) / 1_000_000m;
    }

    private static UsageTotals Totals(
        List<CallGroup> groups,
        List<ModelUsage> models,
        List<decimal> questionCosts
    )
    {
        // Embeddings have no cache: counting their tokens would hide how well Claude's prompts cache.
        var prompts = groups.Where(g =>
            g.Purpose is not (LlmPurpose.EmbedQuery or LlmPurpose.EmbedIngest)
        );
        var sent = prompts.Sum(g => g.InputTokens + g.CacheReadTokens + g.CacheWriteTokens);
        var read = prompts.Sum(g => g.CacheReadTokens);

        var sorted = questionCosts.Order().ToList();
        return new UsageTotals(
            groups.Sum(g => g.Calls),
            groups.Sum(g => g.CostUsd),
            models.Sum(m => m.CacheSavingsUsd),
            sent == 0 ? 0 : Math.Round((decimal)read / sent, 4),
            sorted.Count,
            sorted.Count == 0 ? 0 : Math.Round(sorted.Average(), 10),
            Percentile(sorted, 0.95m)
        );
    }

    /// <summary>Nearest rank: the smallest cost that this share of the answers does not exceed.</summary>
    private static decimal Percentile(List<decimal> sorted, decimal share)
    {
        if (sorted.Count == 0)
        {
            return 0;
        }

        var rank = (int)Math.Ceiling(share * sorted.Count);
        return sorted[rank - 1];
    }

    private sealed record CallGroup(
        DateOnly Day,
        LlmPurpose Purpose,
        string Model,
        int Calls,
        long InputTokens,
        long OutputTokens,
        long CacheReadTokens,
        long CacheWriteTokens,
        decimal CostUsd
    );
}
