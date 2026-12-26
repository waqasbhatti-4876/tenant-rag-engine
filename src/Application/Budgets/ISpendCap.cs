namespace TenantRag.Application.Budgets;

/// <summary>
/// The demo kill switch (07 §7): what all tenants together may spend on AI in one day (UTC). When it
/// is reached, no more questions are answered until the next day. Off unless Demo:DailySpendCapUsd is set.
/// </summary>
public interface ISpendCap
{
    Task<bool> IsReachedAsync(CancellationToken cancellationToken);
}
