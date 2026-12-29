using TenantRag.Domain.Common;
using TenantRag.Domain.Deals;

namespace TenantRag.Domain.UnitTests.Deals;

public class DealTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly DealDetails Details = new(
        Name: "Harbour Court",
        BorrowerName: "Harbour Holdings",
        PropertyType: PropertyType.Office,
        City: "Rotterdam",
        FloorAreaM2: 1_200m,
        PurchasePrice: 3_100_000m,
        LoanAmount: 2_500_000m,
        StatedNoi: 230_000m,
        Currency: "USD",
        AnnualRate: 0.065m,
        AmortizationYears: 25
    );

    private static Deal NewDeal(DealDetails? details = null) =>
        Deal.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "CF-4092",
            details ?? Details,
            Now
        );

    private static Deal DealIn(DealStatus status)
    {
        var deal = NewDeal();
        if (status is DealStatus.InReview or DealStatus.Decided)
            deal.StartReview();
        if (status is DealStatus.Decided)
            deal.MarkDecided();
        return deal;
    }

    [Fact]
    public void Create_starts_as_draft_and_keeps_every_figure()
    {
        var tenantId = Guid.CreateVersion7();
        var createdBy = Guid.CreateVersion7();

        var deal = Deal.Create(tenantId, createdBy, "CF-4092", Details, Now);

        Assert.Equal(tenantId, deal.TenantId);
        Assert.Equal(createdBy, deal.CreatedBy);
        Assert.Equal(Now, deal.CreatedAt);
        Assert.Equal(DealStatus.Draft, deal.Status);
        Assert.Equal(Details, DetailsOf(deal));
    }

    [Fact]
    public void Create_cleans_up_what_was_typed()
    {
        var typed = Details with
        {
            Name = " Harbour Court ",
            BorrowerName = " Harbour Holdings ",
            City = " Rotterdam ",
            Currency = " usd ",
        };

        var deal = Deal.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            " cf-4092 ",
            typed,
            Now
        );

        Assert.Equal("CF-4092", deal.Reference);
        Assert.Equal(Details, DetailsOf(deal));
    }

    [Fact]
    public void Create_needs_a_tenant_a_creator_and_a_reference()
    {
        var id = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => Deal.Create(Guid.Empty, id, "CF-1", Details, Now));
        Assert.Throws<ArgumentException>(() => Deal.Create(id, Guid.Empty, "CF-1", Details, Now));
        Assert.Throws<ArgumentException>(() => Deal.Create(id, id, " ", Details, Now));
    }

    public static TheoryData<string, DealDetails> BadDetails =>
        new()
        {
            { "no name", Details with { Name = " " } },
            { "no borrower", Details with { BorrowerName = " " } },
            { "no city", Details with { City = " " } },
            { "no floor area", Details with { FloorAreaM2 = 0m } },
            { "no price", Details with { PurchasePrice = 0m } },
            { "no loan", Details with { LoanAmount = 0m } },
            { "negative rate", Details with { AnnualRate = -0.01m } },
            { "rate typed as a percentage", Details with { AnnualRate = 6.5m } },
            { "rate of exactly 100%", Details with { AnnualRate = 1m } },
            { "no years", Details with { AmortizationYears = 0 } },
            { "too many years", Details with { AmortizationYears = 51 } },
            { "currency too long", Details with { Currency = "EURO" } },
            { "currency with a digit", Details with { Currency = "US1" } },
        };

    [Theory]
    [MemberData(nameof(BadDetails))]
    public void A_refused_update_leaves_the_deal_as_it_was(string reason, DealDetails bad)
    {
        var deal = NewDeal();

        var error = Record.Exception(() => deal.Update(bad with { StatedNoi = 1m }));

        Assert.True(error is ArgumentException, reason);
        Assert.Equal(Details, DetailsOf(deal));
        Assert.ThrowsAny<ArgumentException>(() => NewDeal(bad));
    }

    [Fact]
    public void Unusual_but_possible_figures_are_accepted()
    {
        var unusual = Details with { StatedNoi = -5_000m, AnnualRate = 0m, AmortizationYears = 50 };

        Assert.Equal(unusual, DetailsOf(NewDeal(unusual)));
    }

    [Fact]
    public void A_draft_can_be_changed()
    {
        var deal = NewDeal();
        var changed = Details with { LoanAmount = 2_300_000m, City = "Utrecht" };

        deal.Update(changed);

        Assert.Equal(changed, DetailsOf(deal));
    }

    [Theory]
    [InlineData(DealStatus.InReview)]
    [InlineData(DealStatus.Decided)]
    public void Only_a_draft_can_be_changed(DealStatus status)
    {
        var deal = DealIn(status);

        Assert.Throws<DomainException>(() => deal.Update(Details with { LoanAmount = 1m }));
        Assert.Equal(Details, DetailsOf(deal));
    }

    [Fact]
    public void A_run_without_a_decision_gives_the_deal_back()
    {
        var deal = DealIn(DealStatus.InReview);

        deal.ReturnToDraft();

        Assert.Equal(DealStatus.Draft, deal.Status);
        deal.StartReview(); // and a new run can start
        Assert.Equal(DealStatus.InReview, deal.Status);
    }

    [Fact]
    public void An_approved_decision_is_final()
    {
        var deal = DealIn(DealStatus.Decided);

        Assert.Equal(DealStatus.Decided, deal.Status);
        Assert.Throws<DomainException>(deal.StartReview);
        Assert.Throws<DomainException>(deal.ReturnToDraft);
        Assert.Throws<DomainException>(deal.MarkDecided);
    }

    [Fact]
    public void A_draft_cannot_be_decided_without_a_review()
    {
        var deal = NewDeal();

        Assert.Throws<DomainException>(deal.MarkDecided);
        Assert.Throws<DomainException>(deal.ReturnToDraft);
        Assert.Equal(DealStatus.Draft, deal.Status);
    }

    [Fact]
    public void Two_runs_cannot_review_the_same_deal()
    {
        var deal = DealIn(DealStatus.InReview);

        Assert.Throws<DomainException>(deal.StartReview);
    }

    private static DealDetails DetailsOf(Deal deal) =>
        new(
            deal.Name,
            deal.BorrowerName,
            deal.PropertyType,
            deal.City,
            deal.FloorAreaM2,
            deal.PurchasePrice,
            deal.LoanAmount,
            deal.StatedNoi,
            deal.Currency,
            deal.AnnualRate,
            deal.AmortizationYears
        );
}
