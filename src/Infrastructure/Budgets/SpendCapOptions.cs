namespace TenantRag.Infrastructure.Budgets;

/// <summary>Section "Demo" (09 §4): the kill switch of the public demo (07 §7).</summary>
public sealed class SpendCapOptions
{
    public const string SectionName = "Demo";

    /// <summary>
    /// What all tenants together may spend on AI in one day (UTC), in dollars; no cap when not set.
    /// Set on the public demo only: a local run of the evals would soon reach it.
    /// </summary>
    public decimal? DailySpendCapUsd { get; init; }
}
