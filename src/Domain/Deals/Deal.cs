using TenantRag.Domain.Common;

namespace TenantRag.Domain.Deals;

/// <summary>A loan application for one property: the thing a due diligence run checks.</summary>
public sealed class Deal : Entity, ITenantOwned
{
    public const int MaxAmortizationYears = 50;

    public Guid TenantId { get; private set; }

    /// <summary>The tenant's own number for the deal, e.g. CF-4092. Unique per tenant.</summary>
    public string Reference { get; private set; } = null!;

    public string Name { get; private set; } = null!;
    public string BorrowerName { get; private set; } = null!;
    public PropertyType PropertyType { get; private set; }
    public string City { get; private set; } = null!;
    public decimal FloorAreaM2 { get; private set; }
    public decimal PurchasePrice { get; private set; }
    public decimal LoanAmount { get; private set; }
    public decimal StatedNoi { get; private set; }
    public string Currency { get; private set; } = null!;
    public decimal AnnualRate { get; private set; }
    public int AmortizationYears { get; private set; }
    public DealStatus Status { get; private set; }
    public Guid CreatedBy { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Deal() { } // used by EF Core

    public static Deal Create(
        Guid tenantId,
        Guid createdBy,
        string reference,
        DealDetails details,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (createdBy == Guid.Empty)
            throw new ArgumentException("Creator is required.", nameof(createdBy));
        ArgumentException.ThrowIfNullOrWhiteSpace(reference);

        var deal = new Deal
        {
            TenantId = tenantId,
            Reference = reference.Trim().ToUpperInvariant(), // cf-4092 and CF-4092 are the same deal
            Status = DealStatus.Draft,
            CreatedBy = createdBy,
            CreatedAt = now,
        };
        deal.Apply(details);
        return deal;
    }

    /// <summary>Changes the figures. Only in Draft: a run must not see them move.</summary>
    public void Update(DealDetails details)
    {
        if (Status != DealStatus.Draft)
            throw new DomainException($"Deal {Reference} cannot be changed while it is {Status}.");
        Apply(details);
    }

    // ---- Status: Draft -> InReview -> Decided, or back to Draft ----

    /// <summary>A run starts.</summary>
    public void StartReview() => Move(DealStatus.Draft, DealStatus.InReview);

    /// <summary>The run ended without a decision: rejected, failed, cancelled or expired.</summary>
    public void ReturnToDraft() => Move(DealStatus.InReview, DealStatus.Draft);

    /// <summary>The approved decision was written.</summary>
    public void MarkDecided() => Move(DealStatus.InReview, DealStatus.Decided);

    private void Move(DealStatus from, DealStatus to)
    {
        if (Status != from)
            throw new DomainException($"Deal {Reference} cannot move from {Status} to {to}.");
        Status = to;
    }

    // Checks everything before it changes anything, so a refused update leaves the deal as it was.
    private void Apply(DealDetails details)
    {
        ArgumentNullException.ThrowIfNull(details);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.Name);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.BorrowerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(details.City);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(details.FloorAreaM2);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(details.PurchasePrice);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(details.LoanAmount);
        ArgumentOutOfRangeException.ThrowIfNegative(details.AnnualRate);
        // 6.5 instead of 0.065 is an easy mistake, and it would ruin the DSCR.
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(details.AnnualRate, 1m);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(details.AmortizationYears);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(
            details.AmortizationYears,
            MaxAmortizationYears
        );
        var currency = CurrencyCode.Normalize(details.Currency);

        Name = details.Name.Trim();
        BorrowerName = details.BorrowerName.Trim();
        PropertyType = details.PropertyType;
        City = details.City.Trim();
        FloorAreaM2 = details.FloorAreaM2;
        PurchasePrice = details.PurchasePrice;
        LoanAmount = details.LoanAmount;
        StatedNoi = details.StatedNoi;
        Currency = currency;
        AnnualRate = details.AnnualRate;
        AmortizationYears = details.AmortizationYears;
    }
}
