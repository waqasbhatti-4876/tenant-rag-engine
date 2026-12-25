using TenantRag.Application.Budgets;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.Usage;

/// <summary>What the current tenant's AI calls cost, for the admin usage page (05 §7, 07 §6).</summary>
public interface IUsageReports
{
    /// <param name="from">The first day (UTC) of the report.</param>
    /// <param name="to">The last day (UTC) of the report, included.</param>
    Task<UsageReport> GetAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken);
}

/// <param name="Budget">This calendar month, whatever the days of the report.</param>
/// <param name="Days">Cost per day and purpose; only days with calls, oldest first.</param>
/// <param name="Purposes">Most expensive first.</param>
/// <param name="Models">Most expensive first.</param>
public sealed record UsageReport(
    DateOnly From,
    DateOnly To,
    UsageBudget Budget,
    UsageTotals Totals,
    IReadOnlyList<DailyCost> Days,
    IReadOnlyList<PurposeUsage> Purposes,
    IReadOnlyList<ModelUsage> Models
);

/// <param name="UsedShare">Spent as a share of the budget: 0.5 is half, 1 is all of it.</param>
public sealed record UsageBudget(
    decimal SpentUsd,
    decimal BudgetUsd,
    decimal UsedShare,
    BudgetLevel Level
);

/// <param name="CacheSavingsUsd">What the cached prompt tokens would have cost at the normal input price, minus what they cost (07 §6).</param>
/// <param name="CacheHitShare">Cached prompt tokens read, as a share of all prompt tokens sent to Claude (embeddings have no cache).</param>
/// <param name="Questions">Answered questions: the calls linked to an answer, counted once per answer.</param>
/// <param name="AverageQuestionCostUsd">Everything one answer cost (plan, embedding, answer), on average.</param>
/// <param name="P95QuestionCostUsd">95% of the answers cost this or less.</param>
public sealed record UsageTotals(
    int Calls,
    decimal CostUsd,
    decimal CacheSavingsUsd,
    decimal CacheHitShare,
    int Questions,
    decimal AverageQuestionCostUsd,
    decimal P95QuestionCostUsd
);

public sealed record DailyCost(DateOnly Day, LlmPurpose Purpose, decimal CostUsd);

public sealed record PurposeUsage(
    LlmPurpose Purpose,
    int Calls,
    long InputTokens,
    long OutputTokens,
    decimal CostUsd
);

public sealed record ModelUsage(
    string Model,
    int Calls,
    long InputTokens,
    long OutputTokens,
    long CacheReadTokens,
    long CacheWriteTokens,
    decimal CostUsd,
    decimal CacheSavingsUsd
);
