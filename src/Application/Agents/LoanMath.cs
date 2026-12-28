namespace TenantRag.Application.Agents;

/// <param name="Ltv">Loan to value, 0.80 = 80%; null when the value is not known.</param>
/// <param name="AnnualDebtService">Interest and repayment of one year.</param>
/// <param name="Dscr">Income / debt service; null when the income is not known.</param>
public sealed record LoanMetrics(decimal? Ltv, decimal AnnualDebtService, decimal? Dscr);

/// <summary>
/// The loan figures (POC 2, 03 §5). Always C#, never a model. Nothing is rounded here: rules
/// compare the exact values, and only the screen rounds.
/// </summary>
public static class LoanMath
{
    public const int MaxYears = 50;
    private const int MonthsPerYear = 12;

    /// <param name="value">What the property is worth; null, zero or less means not known.</param>
    /// <param name="noi">Net operating income of one year; may be negative, null means not known.</param>
    /// <param name="annualRate">0.065 = 6.5%.</param>
    public static LoanMetrics Calculate(
        decimal loan,
        decimal? value,
        decimal? noi,
        decimal annualRate,
        int years
    )
    {
        var debtService = AnnualDebtService(loan, annualRate, years);
        return new LoanMetrics(value > 0 ? loan / value : null, debtService, noi / debtService);
    }

    /// <summary>
    /// The careful choice between what the application says and what a document proves. Not known
    /// without proof: the application alone is only a claim.
    /// </summary>
    public static decimal? Lower(decimal stated, decimal? evidenced) =>
        evidenced is { } proven ? Math.Min(stated, proven) : null;

    /// <summary>Twelve equal monthly payments (an annuity).</summary>
    private static decimal AnnualDebtService(decimal loan, decimal annualRate, int years)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(loan);
        ArgumentOutOfRangeException.ThrowIfNegative(annualRate);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(annualRate, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(years, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(years, MaxYears);

        if (annualRate == 0)
            return loan / years;

        // (1 + rate) ^ months. Multiplied in a loop, because Math.Pow works in double.
        var monthlyRate = annualRate / MonthsPerYear;
        var growth = 1m;
        for (var month = 0; month < years * MonthsPerYear; month++)
            growth *= 1 + monthlyRate;

        // The share of the loan first, then times the loan: loan * growth could overflow.
        var monthlyShare = monthlyRate * growth / (growth - 1);
        return loan * monthlyShare * MonthsPerYear;
    }
}
