using TenantRag.Application.Agents;

namespace TenantRag.Application.UnitTests.Agents;

public sealed class LoanMathTests
{
    // Calculated outside this code (03 §5). Strings, because an attribute cannot hold a decimal.
    [Theory]
    [InlineData("2980000", "245000", "0.8389", "1.2095")]
    [InlineData("3600000", "290000", "0.6944", "1.4317")]
    public void Metrics_match_the_figures_calculated_by_hand(
        string value,
        string noi,
        string ltv,
        string dscr
    )
    {
        var metrics = LoanMath.Calculate(2_500_000, D(value), D(noi), 0.065m, 25);

        Assert.Equal(202_562.15m, Math.Round(metrics.AnnualDebtService, 2));
        Assert.Equal(D(ltv), Math.Round(metrics.Ltv!.Value, 4));
        Assert.Equal(D(dscr), Math.Round(metrics.Dscr!.Value, 4));
    }

    [Fact]
    public void Exactly_80_percent_stays_exactly_80_percent()
    {
        Assert.Equal(0.8m, LoanMath.Calculate(2_400_000, 3_000_000, null, 0.065m, 25).Ltv);
    }

    [Fact]
    public void Without_interest_the_loan_is_repaid_in_equal_parts()
    {
        var metrics = LoanMath.Calculate(1_000_000, null, 100_000, 0, 20);

        Assert.Equal(50_000m, metrics.AnnualDebtService);
        Assert.Equal(2m, metrics.Dscr);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-1)]
    public void A_value_that_is_not_known_gives_no_ltv(int? value)
    {
        Assert.Null(LoanMath.Calculate(1_000_000, value, 100_000, 0.05m, 20).Ltv);
    }

    [Fact]
    public void An_income_that_is_not_known_gives_no_dscr_but_a_loss_does()
    {
        Assert.Null(LoanMath.Calculate(1_000_000, 2_000_000, null, 0, 20).Dscr);
        Assert.Equal(-0.2m, LoanMath.Calculate(1_000_000, 2_000_000, -10_000, 0, 20).Dscr);
    }

    [Fact]
    public void The_lower_figure_counts_and_a_claim_without_proof_does_not()
    {
        Assert.Equal(90m, LoanMath.Lower(stated: 100, evidenced: 90));
        Assert.Equal(100m, LoanMath.Lower(stated: 100, evidenced: 110));
        Assert.Null(LoanMath.Lower(stated: 100, evidenced: null));
    }

    [Fact]
    public void The_largest_amount_the_database_can_hold_does_not_overflow()
    {
        var metrics = LoanMath.Calculate(9_999_999_999_999_999.99m, 1, 1, 1, LoanMath.MaxYears);

        Assert.Equal(9_999_999_999_999_999.99m, metrics.AnnualDebtService, precision: 2);
    }

    [Theory]
    [InlineData(0, "0.05", 20)]
    [InlineData(-1, "0.05", 20)]
    [InlineData(1_000, "-0.01", 20)]
    [InlineData(1_000, "1.01", 20)] // 6.5 instead of 0.065
    [InlineData(1_000, "0.05", 0)]
    [InlineData(1_000, "0.05", 51)]
    public void Impossible_terms_are_refused(int loan, string rate, int years)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LoanMath.Calculate(loan, 1, 1, D(rate), years)
        );
    }

    private static decimal D(string number) =>
        decimal.Parse(number, System.Globalization.CultureInfo.InvariantCulture);
}
