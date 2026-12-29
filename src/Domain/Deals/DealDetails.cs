namespace TenantRag.Domain.Deals;

/// <summary>What the analyst types from the loan application. Nothing here is proven yet.</summary>
/// <param name="StatedNoi">Net operating income per year. Can be negative: a building can lose money.</param>
/// <param name="AnnualRate">As a fraction: 0.065 is 6.5%.</param>
public sealed record DealDetails(
    string Name,
    string BorrowerName,
    PropertyType PropertyType,
    string City,
    decimal FloorAreaM2,
    decimal PurchasePrice,
    decimal LoanAmount,
    decimal StatedNoi,
    string Currency,
    decimal AnnualRate,
    int AmortizationYears
);
