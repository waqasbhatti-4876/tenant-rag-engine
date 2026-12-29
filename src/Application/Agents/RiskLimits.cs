namespace TenantRag.Application.Agents;

/// <summary>
/// The limits of the rules (03 §5). Demo values, not lending advice. Change the version with any
/// limit: it is stored with each approval.
/// </summary>
public sealed record RiskLimits
{
    public string Version { get; init; } = "rules.v1";

    public decimal MaxLtv { get; init; } = 0.80m;
    public decimal CriticalLtv { get; init; } = 0.90m;
    public decimal MinDscr { get; init; } = 1.25m;
    public decimal CriticalDscr { get; init; } = 1.00m;

    /// <summary>The appraised value as a share of the purchase price.</summary>
    public decimal MinValueToPrice { get; init; } = 0.98m;

    public decimal MaxComparablesGap { get; init; } = 0.15m;
    public int MinComparables { get; init; } = 3;
    public int ComparablesMonths { get; init; } = 24;
    public int MaxValuationMonths { get; init; } = 6;
    public decimal MaxNoiGap { get; init; } = 0.02m;
    public decimal MaxTenantShare { get; init; } = 0.40m;
}
