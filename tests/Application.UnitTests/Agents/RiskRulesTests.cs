using System.Globalization;
using TenantRag.Application.Agents;
using TenantRag.Domain.Agents;

namespace TenantRag.Application.UnitTests.Agents;

public sealed class RiskRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 29);

    // A clean deal: every test changes one thing. Without interest, 100,000 of debt service a year.
    private static readonly DealTerms Deal = new(
        LoanAmount: 2_000_000,
        PurchasePrice: 4_000_000,
        StatedNoi: 200_000,
        Currency: "USD",
        AnnualRate: 0,
        AmortizationYears: 20
    );

    private static readonly ProvenFacts Facts = new(
        AppraisedValue: Usd(4_000_000),
        ValuationDate: Today.AddMonths(-1),
        FloorAreaM2: 1_000,
        Noi: Usd(200_000),
        TenantRents: [Usd(30), Usd(35), Usd(35)]
    );

    private static readonly AgentCheck[] AllPass =
    [
        new(CheckCodes.ValueIndependent, CheckOutcome.Pass, "ok"),
        new(CheckCodes.KycIdentity, CheckOutcome.Pass, "ok"),
        new(CheckCodes.KycOwners, CheckOutcome.Pass, "ok"),
        new(CheckCodes.KycSignature, CheckOutcome.Pass, "ok"),
        new(CheckCodes.AmlFlag, CheckOutcome.Pass, "ok"),
    ];

    private static readonly ComparableSale[] Sales = [Sale(3_900), Sale(4_000), Sale(4_100)];

    [Fact]
    public void A_clean_deal_passes_all_twelve_checks()
    {
        var result = Assess();

        Assert.Equal(12, result.Findings.Select(f => f.CheckCode).Distinct().Count());
        Assert.Equal(12, result.Findings.Count);
        Assert.All(result.Findings, f => Assert.Equal(CheckOutcome.Pass, f.Outcome));
        Assert.All(result.Findings, f => Assert.Equal(Severity.Info, f.Severity));
        Assert.Equal(Severity.Info, result.RiskLevel);
        Assert.Equal(Proposal.ApproveLoan, result.Proposal);
        Assert.Equal("rules.v1", result.RulesVersion);
    }

    [Theory]
    [InlineData(3_200_000, CheckOutcome.Pass, Severity.Info)] // exactly 80%
    [InlineData(3_200_001, CheckOutcome.Fail, Severity.High)]
    [InlineData(3_600_000, CheckOutcome.Fail, Severity.High)] // exactly 90%
    [InlineData(3_600_001, CheckOutcome.Fail, Severity.Critical)]
    public void Ltv_limit(int loan, CheckOutcome outcome, Severity severity)
    {
        // The income grows with the loan, so only the LTV changes.
        var result = Assess(
            Deal with
            {
                LoanAmount = loan,
                StatedNoi = 400_000,
            },
            Facts with
            {
                Noi = Usd(400_000),
            }
        );

        AssertFinding(result, CheckCodes.LtvLimit, outcome, severity);
    }

    [Theory]
    [InlineData(125_000, CheckOutcome.Pass, Severity.Info)] // exactly 1.25
    [InlineData(124_999, CheckOutcome.Fail, Severity.High)]
    [InlineData(100_000, CheckOutcome.Fail, Severity.High)] // exactly 1.00
    [InlineData(99_999, CheckOutcome.Fail, Severity.Critical)]
    public void Dscr_minimum(int noi, CheckOutcome outcome, Severity severity)
    {
        var result = Assess(Deal with { StatedNoi = noi }, Facts with { Noi = Usd(noi) });

        AssertFinding(result, CheckCodes.DscrMin, outcome, severity);
    }

    [Fact]
    public void Ltv_and_dscr_use_the_lower_figure()
    {
        var result = Assess(
            facts: Facts with
            {
                AppraisedValue = Usd(2_500_000),
                Noi = Usd(90_000),
            }
        );
        Assert.Equal(0.8m, result.Metrics.Ltv);
        Assert.Equal(0.9m, result.Metrics.Dscr);

        result = Assess(facts: Facts with { AppraisedValue = Usd(9_000_000), Noi = Usd(900_000) });
        Assert.Equal(0.5m, result.Metrics.Ltv); // the purchase price
        Assert.Equal(2m, result.Metrics.Dscr); // the stated income
    }

    [Theory]
    [InlineData(3_920_000, CheckOutcome.Pass, Severity.Info)] // exactly 98%
    [InlineData(3_919_999, CheckOutcome.Fail, Severity.High)]
    public void Value_match(int appraised, CheckOutcome outcome, Severity severity)
    {
        var result = Assess(facts: Facts with { AppraisedValue = Usd(appraised) });

        AssertFinding(result, CheckCodes.ValueMatch, outcome, severity);
    }

    [Theory]
    [InlineData("1000", CheckOutcome.Pass, Severity.Info)] // 4,000 per m², the median
    [InlineData("869.57", CheckOutcome.Pass, Severity.Info)] // just under 4,600: +15%
    [InlineData("869.56", CheckOutcome.Fail, Severity.Medium)]
    [InlineData("1176.47", CheckOutcome.Pass, Severity.Info)] // just over 3,400: -15%
    [InlineData("1176.48", CheckOutcome.Fail, Severity.Medium)]
    [InlineData("0", CheckOutcome.NotEvidenced, Severity.Medium)]
    public void Value_against_comparable_sales(string area, CheckOutcome outcome, Severity severity)
    {
        var floorArea = decimal.Parse(area, CultureInfo.InvariantCulture);
        var result = Assess(facts: Facts with { FloorAreaM2 = floorArea });

        AssertFinding(result, CheckCodes.ValueComparables, outcome, severity);
    }

    [Fact]
    public void An_even_number_of_sales_has_its_median_in_the_middle()
    {
        // Median 4,000, between 3,000 and 5,000. Either of those alone would fail.
        var result = Assess(sales: [Sale(5_000), Sale(1_000), Sale(9_000), Sale(3_000)]);

        AssertFinding(result, CheckCodes.ValueComparables, CheckOutcome.Pass, Severity.Info);
    }

    [Fact]
    public void Only_recent_sales_in_the_same_currency_count()
    {
        ComparableSale[] two = [Sale(4_000), Sale(4_000)];
        var limit = Today.AddMonths(-24);

        Assert.Equal(CheckOutcome.Pass, With(Sale(4_000) with { SoldOn = limit }));
        Assert.Equal(
            CheckOutcome.NotEvidenced,
            With(Sale(4_000) with { SoldOn = limit.AddDays(-1) })
        );
        Assert.Equal(
            CheckOutcome.NotEvidenced,
            With(Sale(4_000) with { SoldOn = Today.AddDays(1) })
        );
        Assert.Equal(CheckOutcome.NotEvidenced, With(Sale(4_000) with { FloorAreaM2 = 0 }));
        Assert.Equal(
            CheckOutcome.NotEvidenced,
            With(Sale(4_000) with { Price = new Money(400_000, "EUR") })
        );

        CheckOutcome With(ComparableSale third) =>
            Finding(Assess(sales: [.. two, third]), CheckCodes.ValueComparables).Outcome;
    }

    [Theory]
    [InlineData("2026-12-29", CheckOutcome.Pass, Severity.Info)]
    [InlineData("2026-06-29", CheckOutcome.Pass, Severity.Info)] // exactly 6 months
    [InlineData("2026-06-28", CheckOutcome.Fail, Severity.Medium)]
    [InlineData("2026-12-30", CheckOutcome.Fail, Severity.Medium)] // in the future
    public void Valuation_age(string date, CheckOutcome outcome, Severity severity)
    {
        var valuedOn = DateOnly.Parse(date, CultureInfo.InvariantCulture);
        var result = Assess(facts: Facts with { ValuationDate = valuedOn });

        AssertFinding(result, CheckCodes.ValueAge, outcome, severity);
    }

    [Theory]
    [InlineData(204_000, CheckOutcome.Pass, Severity.Info)] // exactly 2% above
    [InlineData(204_001, CheckOutcome.Fail, Severity.High)]
    [InlineData(196_000, CheckOutcome.Pass, Severity.Info)] // exactly 2% below
    [InlineData(195_999, CheckOutcome.Fail, Severity.High)]
    public void Stated_income_against_the_rent_roll(
        int stated,
        CheckOutcome outcome,
        Severity severity
    )
    {
        var result = Assess(Deal with { StatedNoi = stated });

        AssertFinding(result, CheckCodes.NoiMatch, outcome, severity);
    }

    [Theory]
    [InlineData(40, CheckOutcome.Pass, Severity.Info)] // exactly 40%
    [InlineData(41, CheckOutcome.Fail, Severity.Medium)]
    public void Tenant_concentration(int largest, CheckOutcome outcome, Severity severity)
    {
        Money[] rents = [Usd(30), Usd(largest), Usd(70 - largest)];
        var result = Assess(facts: Facts with { TenantRents = rents });

        AssertFinding(result, CheckCodes.TenantConcentration, outcome, severity);
    }

    [Theory]
    [InlineData(CheckCodes.ValueIndependent, Severity.High, Severity.Medium)]
    [InlineData(CheckCodes.KycIdentity, Severity.Critical, Severity.High)]
    [InlineData(CheckCodes.KycOwners, Severity.High, Severity.High)]
    [InlineData(CheckCodes.KycSignature, Severity.High, Severity.High)]
    [InlineData(CheckCodes.AmlFlag, Severity.Critical, Severity.High)]
    public void An_agent_reports_and_the_rules_set_the_severity(
        string code,
        Severity failed,
        Severity open
    )
    {
        AgentCheck[] others = [.. AllPass.Where(check => check.CheckCode != code)];
        AgentCheck fail = new(code, CheckOutcome.Fail, "p. 3");
        AgentCheck notEvidenced = new(code, CheckOutcome.NotEvidenced, "?");
        AgentCheck pass = new(code, CheckOutcome.Pass, "ok");

        AssertFinding(Assess(checks: [.. others, fail]), code, CheckOutcome.Fail, failed);
        AssertFinding(
            Assess(checks: [.. others, notEvidenced]),
            code,
            CheckOutcome.NotEvidenced,
            open
        );
        AssertFinding(Assess(checks: others), code, CheckOutcome.NotEvidenced, open); // left out
        // Two answers: the worst counts, in any order.
        AssertFinding(Assess(checks: [.. others, pass, fail]), code, CheckOutcome.Fail, failed);
        AssertFinding(Assess(checks: [.. others, fail, pass]), code, CheckOutcome.Fail, failed);
    }

    [Fact]
    public void An_agent_cannot_answer_a_calculated_check()
    {
        var result = Assess(
            Deal with
            {
                LoanAmount = 3_900_000,
            },
            checks: [.. AllPass, new(CheckCodes.LtvLimit, CheckOutcome.Pass, "all fine")]
        );

        AssertFinding(result, CheckCodes.LtvLimit, CheckOutcome.Fail, Severity.Critical);
        Assert.Equal(12, result.Findings.Count);
    }

    [Fact]
    public void Without_any_evidence_nothing_passes()
    {
        var result = Assess(facts: new ProvenFacts(null, null, null, null, null), checks: []);

        Assert.All(result.Findings, f => Assert.Equal(CheckOutcome.NotEvidenced, f.Outcome));
        Assert.Equal(
            [
                CheckCodes.ValueComparables,
                CheckCodes.ValueAge,
                CheckCodes.TenantConcentration,
                CheckCodes.ValueIndependent,
            ],
            result.Findings.Where(f => f.Severity == Severity.Medium).Select(f => f.CheckCode)
        );
        Assert.Equal(8, result.Findings.Count(f => f.Severity == Severity.High));
        Assert.Equal(Proposal.ReferToCommittee, result.Proposal); // open is not failed
    }

    [Fact]
    public void An_amount_in_another_currency_proves_nothing()
    {
        var result = Assess(
            facts: Facts with
            {
                AppraisedValue = new Money(4_000_000, "EUR"),
                Noi = new Money(200_000, "EUR"),
                TenantRents = [Usd(30), Usd(35), new Money(35, "EUR")],
            }
        );

        string[] open =
        [
            CheckCodes.LtvLimit,
            CheckCodes.DscrMin,
            CheckCodes.ValueMatch,
            CheckCodes.ValueComparables,
            CheckCodes.NoiMatch,
            CheckCodes.TenantConcentration,
        ];
        Assert.Equal(
            open,
            result
                .Findings.Where(f => f.Outcome == CheckOutcome.NotEvidenced)
                .Select(f => f.CheckCode)
        );
        Assert.Null(result.Metrics.Ltv);
        Assert.Null(result.Metrics.Dscr);

        // The same currency in other letters is still the same.
        result = Assess(facts: Facts with { AppraisedValue = new Money(4_000_000, "usd") });
        Assert.Equal(0.5m, result.Metrics.Ltv);
    }

    [Fact]
    public void Ltv_and_dscr_together_are_a_decline_but_one_alone_is_not()
    {
        var highLtv = Deal with { LoanAmount = 3_400_000 }; // 85%, debt service 170,000
        var enough = Facts with { Noi = Usd(250_000) };
        var tooLow = Facts with { Noi = Usd(200_000) };

        Assert.Equal(
            Proposal.ReferToCommittee,
            Assess(highLtv with { StatedNoi = 250_000 }, enough).Proposal
        );
        Assert.Equal(
            Proposal.ReferToCommittee,
            Assess(Deal with { StatedNoi = 110_000 }, Facts with { Noi = Usd(110_000) }).Proposal
        );
        var both = Assess(highLtv, tooLow);
        Assert.Equal(Severity.High, both.RiskLevel); // nothing critical, and still a decline
        Assert.Equal(Proposal.Decline, both.Proposal);
    }

    /// <summary>The planted issues of the eight demo deals (03 §8).</summary>
    [Fact]
    public void The_demo_deals_get_the_expected_proposal()
    {
        var harbourCourt = Assess(
            new DealTerms(2_500_000, 3_000_000, 245_000, "USD", 0.065m, 25),
            Facts with
            {
                AppraisedValue = Usd(2_980_000),
                Noi = Usd(245_000),
            },
            Failing(CheckCodes.KycSignature)
        );
        Assert.Equal(Proposal.Decline, harbourCourt.Proposal);
        Assert.Contains("83.89%", Finding(harbourCourt, CheckCodes.LtvLimit).Detail);
        Assert.Contains("1.21", Finding(harbourCourt, CheckCodes.DscrMin).Detail);

        // Mill Lane and Station Yard
        Assert.Equal(Proposal.ApproveLoan, Assess().Proposal);

        var orchardHouse = Assess(Deal with { StatedNoi = 218_000 });
        Assert.Equal(Proposal.ReferToCommittee, orchardHouse.Proposal);

        var quaySeven = Assess(checks: Failing(CheckCodes.KycIdentity));
        Assert.Equal(Proposal.Decline, quaySeven.Proposal);

        var foundryPark = Assess(
            facts: Facts with
            {
                ValuationDate = Today.AddMonths(-11),
                TenantRents = [Usd(62), Usd(38)],
            }
        );
        Assert.Equal(Proposal.ApproveLoan, foundryPark.Proposal);
        Assert.Equal(Severity.Medium, foundryPark.RiskLevel);
        Assert.Equal(2, foundryPark.Findings.Count(f => f.Severity == Severity.Medium));

        var elmTerrace = Assess(checks: [AllPass[0]]); // no KYC file
        Assert.Equal(Proposal.ReferToCommittee, elmTerrace.Proposal);

        var bridgePoint = Assess(checks: Failing(CheckCodes.AmlFlag));
        Assert.Equal(Proposal.Decline, bridgePoint.Proposal);
    }

    private static RiskAssessment Assess(
        DealTerms? deal = null,
        ProvenFacts? facts = null,
        AgentCheck[]? checks = null,
        ComparableSale[]? sales = null
    ) =>
        RiskRules.Assess(
            deal ?? Deal,
            facts ?? Facts,
            checks ?? AllPass,
            sales ?? Sales,
            new RiskLimits(),
            Today
        );

    private static AgentCheck[] Failing(string code) =>
        [
            .. AllPass.Select(check =>
                check.CheckCode == code ? check with { Outcome = CheckOutcome.Fail } : check
            ),
        ];

    private static RiskFinding Finding(RiskAssessment result, string code) =>
        Assert.Single(result.Findings, f => f.CheckCode == code);

    private static void AssertFinding(
        RiskAssessment result,
        string code,
        CheckOutcome outcome,
        Severity severity
    )
    {
        var finding = Finding(result, code);
        Assert.Equal((outcome, severity), (finding.Outcome, finding.Severity));
    }

    private static Money Usd(decimal value) => new(value, "USD");

    private static ComparableSale Sale(decimal pricePerM2) =>
        new(Usd(pricePerM2 * 100), 100, Today.AddMonths(-3));
}
