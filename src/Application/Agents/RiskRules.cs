using System.Globalization;
using TenantRag.Domain.Agents;

namespace TenantRag.Application.Agents;

public sealed record RiskFinding(
    string CheckCode,
    CheckOutcome Outcome,
    Severity Severity,
    string Detail
);

/// <param name="Findings">Always all twelve checks, in a fixed order.</param>
/// <param name="RiskLevel">The highest severity.</param>
public sealed record RiskAssessment(
    IReadOnlyList<RiskFinding> Findings,
    LoanMetrics Metrics,
    Severity RiskLevel,
    Proposal Proposal,
    string RulesVersion
);

/// <summary>
/// From facts to findings and a proposal (POC 2, 03 §5). An agent only reports what a document
/// says; how bad that is and what is proposed is decided here.
/// </summary>
public static class RiskRules
{
    /// <summary>The checks an agent answers, and how bad it is when one fails.</summary>
    private static readonly (string Code, Severity IfFailed)[] AgentChecks =
    [
        (CheckCodes.ValueIndependent, Severity.High),
        (CheckCodes.KycIdentity, Severity.Critical),
        (CheckCodes.KycOwners, Severity.High),
        (CheckCodes.KycSignature, Severity.High),
        (CheckCodes.AmlFlag, Severity.Critical),
    ];

    /// <summary>Open items a decision cannot do without; the others are Medium.</summary>
    private static readonly HashSet<string> HighWhenNotEvidenced =
    [
        CheckCodes.LtvLimit,
        CheckCodes.DscrMin,
        CheckCodes.ValueMatch,
        CheckCodes.NoiMatch,
        CheckCodes.KycIdentity,
        CheckCodes.KycOwners,
        CheckCodes.KycSignature,
        CheckCodes.AmlFlag,
    ];

    public static RiskAssessment Assess(
        DealTerms deal,
        ProvenFacts facts,
        IReadOnlyCollection<AgentCheck> agentChecks,
        IReadOnlyCollection<ComparableSale> sales,
        RiskLimits limits,
        DateOnly today
    )
    {
        // An amount in another currency proves nothing here: there is no conversion.
        var appraised = Amount(facts.AppraisedValue, deal.Currency);
        var noi = Amount(facts.Noi, deal.Currency);
        var metrics = LoanMath.Calculate(
            deal.LoanAmount,
            LoanMath.Lower(deal.PurchasePrice, appraised),
            LoanMath.Lower(deal.StatedNoi, noi),
            deal.AnnualRate,
            deal.AmortizationYears
        );

        RiskFinding[] findings =
        [
            Ltv(metrics.Ltv, limits),
            Dscr(metrics.Dscr, limits),
            ValueMatch(appraised, deal, limits),
            ValueComparables(appraised, facts.FloorAreaM2, sales, deal.Currency, limits, today),
            ValueAge(facts.ValuationDate, limits, today),
            NoiMatch(noi, deal, limits),
            TenantConcentration(facts.TenantRents, deal.Currency, limits),
            .. AgentChecks.Select(check => FromAgent(check.Code, check.IfFailed, agentChecks)),
        ];

        return new RiskAssessment(
            findings,
            metrics,
            findings.Max(finding => finding.Severity),
            Propose(findings),
            limits.Version
        );
    }

    private static Proposal Propose(IReadOnlyCollection<RiskFinding> findings)
    {
        bool Failed(string code) =>
            findings.Any(f => f.CheckCode == code && f.Outcome == CheckOutcome.Fail);

        if (findings.Any(f => f.Severity == Severity.Critical))
            return Proposal.Decline;
        if (Failed(CheckCodes.LtvLimit) && Failed(CheckCodes.DscrMin))
            return Proposal.Decline;
        return findings.Any(f => f.Severity == Severity.High)
            ? Proposal.ReferToCommittee
            : Proposal.ApproveLoan;
    }

    private static RiskFinding Ltv(decimal? ltv, RiskLimits limits) =>
        ltv is { } value
            ? Judge(
                CheckCodes.LtvLimit,
                value <= limits.MaxLtv,
                value > limits.CriticalLtv ? Severity.Critical : Severity.High,
                $"LTV {Percent(value)}, limit {Percent(limits.MaxLtv)}."
            )
            : NotEvidenced(
                CheckCodes.LtvLimit,
                "No proven appraised value in the deal's currency."
            );

    private static RiskFinding Dscr(decimal? dscr, RiskLimits limits) =>
        dscr is { } value
            ? Judge(
                CheckCodes.DscrMin,
                value >= limits.MinDscr,
                value < limits.CriticalDscr ? Severity.Critical : Severity.High,
                $"DSCR {Number(value)}, minimum {Number(limits.MinDscr)}."
            )
            : NotEvidenced(CheckCodes.DscrMin, "No proven income in the deal's currency.");

    private static RiskFinding ValueMatch(decimal? appraised, DealTerms deal, RiskLimits limits) =>
        appraised is { } value
            ? Judge(
                CheckCodes.ValueMatch,
                value >= limits.MinValueToPrice * deal.PurchasePrice,
                Severity.High,
                $"Appraised at {Number(value)}, purchase price {Number(deal.PurchasePrice)}."
            )
            : NotEvidenced(
                CheckCodes.ValueMatch,
                "No proven appraised value in the deal's currency."
            );

    private static RiskFinding ValueComparables(
        decimal? appraised,
        decimal? floorArea,
        IReadOnlyCollection<ComparableSale> sales,
        string currency,
        RiskLimits limits,
        DateOnly today
    )
    {
        const string code = CheckCodes.ValueComparables;
        if (appraised is not { } value || floorArea is not > 0)
            return NotEvidenced(code, "No proven appraised value and floor area.");

        var oldest = today.AddMonths(-limits.ComparablesMonths);
        decimal[] prices =
        [
            .. sales
                .Where(sale => sale.SoldOn >= oldest && sale.SoldOn <= today)
                .Where(sale => sale.FloorAreaM2 > 0)
                .Select(sale => Amount(sale.Price, currency) / sale.FloorAreaM2)
                .OfType<decimal>()
                .Order(),
        ];
        if (prices.Length < limits.MinComparables)
            return NotEvidenced(
                code,
                $"{prices.Length} comparable sales, {limits.MinComparables} needed."
            );

        var middle = prices.Length / 2;
        var median =
            prices.Length % 2 == 1 ? prices[middle] : (prices[middle - 1] + prices[middle]) / 2;
        var price = value / floorArea.Value;
        return Judge(
            code,
            Math.Abs(price - median) <= limits.MaxComparablesGap * median,
            Severity.Medium,
            $"{Number(price)} per m², median of {prices.Length} sales {Number(median)}."
        );
    }

    private static RiskFinding ValueAge(DateOnly? valuedOn, RiskLimits limits, DateOnly today) =>
        valuedOn is { } date
            ? Judge(
                CheckCodes.ValueAge,
                date >= today.AddMonths(-limits.MaxValuationMonths) && date <= today,
                Severity.Medium,
                $"Valued on {date:yyyy-MM-dd}, at most {limits.MaxValuationMonths} months old allowed."
            )
            : NotEvidenced(CheckCodes.ValueAge, "No proven valuation date.");

    private static RiskFinding NoiMatch(decimal? noi, DealTerms deal, RiskLimits limits) =>
        noi is { } proven
            ? Judge(
                CheckCodes.NoiMatch,
                Math.Abs(deal.StatedNoi - proven) <= limits.MaxNoiGap * Math.Abs(proven),
                Severity.High,
                $"Stated income {Number(deal.StatedNoi)}, rent roll {Number(proven)}."
            )
            : NotEvidenced(CheckCodes.NoiMatch, "No proven income in the deal's currency.");

    private static RiskFinding TenantConcentration(
        IReadOnlyList<Money>? rents,
        string currency,
        RiskLimits limits
    )
    {
        const string code = CheckCodes.TenantConcentration;
        var amounts = rents?.Select(rent => Amount(rent, currency)).ToList() ?? [];
        // One unreadable rent makes the total wrong, so then there is no share at all.
        if (amounts.Contains(null) || amounts.Sum() is not > 0)
            return NotEvidenced(code, "No complete rent roll in the deal's currency.");

        var share = amounts.Max()!.Value / amounts.Sum()!.Value;
        return Judge(
            code,
            share <= limits.MaxTenantShare,
            Severity.Medium,
            $"The largest tenant pays {Percent(share)} of the rent, limit {Percent(limits.MaxTenantShare)}."
        );
    }

    /// <summary>
    /// A check the agent left out is an open item. Of several answers the worst counts. Codes that
    /// are not an agent's to answer, such as LTV_LIMIT, are never looked up.
    /// </summary>
    private static RiskFinding FromAgent(
        string code,
        Severity ifFailed,
        IReadOnlyCollection<AgentCheck> checks
    )
    {
        var answer = checks.Where(check => check.CheckCode == code).MaxBy(check => check.Outcome);
        return answer is null || answer.Outcome == CheckOutcome.NotEvidenced
            ? NotEvidenced(code, answer?.Detail ?? "The agent did not answer this check.")
            : Judge(code, answer.Outcome == CheckOutcome.Pass, ifFailed, answer.Detail);
    }

    private static RiskFinding Judge(string code, bool passes, Severity ifFailed, string detail) =>
        passes
            ? new RiskFinding(code, CheckOutcome.Pass, Severity.Info, detail)
            : new RiskFinding(code, CheckOutcome.Fail, ifFailed, detail);

    private static RiskFinding NotEvidenced(string code, string detail) =>
        new(
            code,
            CheckOutcome.NotEvidenced,
            HighWhenNotEvidenced.Contains(code) ? Severity.High : Severity.Medium,
            detail
        );

    private static decimal? Amount(Money? money, string currency) =>
        string.Equals(money?.Currency, currency, StringComparison.OrdinalIgnoreCase)
            ? money?.Value
            : null;

    private static string Percent(decimal share) => $"{Number(share * 100)}%";

    private static string Number(decimal value) =>
        value.ToString("#,0.00", CultureInfo.InvariantCulture);
}
