namespace TenantRag.Application.Budgets;

/// <summary>What the current tenant has spent on AI this month, against its budget (07 §7).</summary>
public interface ITenantBudget
{
    Task<BudgetStatus> GetAsync(CancellationToken cancellationToken);
}

/// <param name="SpentUsd">Every llm_calls row of this calendar month (UTC): answers, plans, embeddings, ingestion.</param>
/// <param name="BudgetUsd">tenants.monthly_budget_usd.</param>
public sealed record BudgetStatus(decimal SpentUsd, decimal BudgetUsd)
{
    /// <summary>From here on, the tenant's admins are warned (07 §7).</summary>
    public const decimal WarningShare = 0.8m;

    /// <summary>Spent as a share of the budget: 0.5 is half. A budget of 0 counts as used up.</summary>
    public decimal UsedShare => BudgetUsd <= 0 ? 1 : SpentUsd / BudgetUsd;

    /// <summary>No more questions this month: they would cost money the tenant has not budgeted.</summary>
    public bool IsUsedUp => UsedShare >= 1;

    public bool IsNearlyUsedUp => UsedShare >= WarningShare;

    /// <summary>What the admin usage page shows: fine, a warning, or used up.</summary>
    public BudgetLevel Level =>
        IsUsedUp ? BudgetLevel.UsedUp
        : IsNearlyUsedUp ? BudgetLevel.Warning
        : BudgetLevel.Ok;
}

public enum BudgetLevel
{
    Ok,

    /// <summary>80% or more is spent: the tenant's admins are warned (07 §7).</summary>
    Warning,

    /// <summary>100% is spent: questions are refused with budget_exceeded.</summary>
    UsedUp,
}
