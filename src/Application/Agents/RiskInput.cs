using TenantRag.Domain.Agents;

namespace TenantRag.Application.Agents;

public sealed record Money(decimal Value, string Currency);

/// <summary>The deal as the application states it.</summary>
public sealed record DealTerms(
    decimal LoanAmount,
    decimal PurchasePrice,
    decimal StatedNoi,
    string Currency,
    decimal AnnualRate,
    int AmortizationYears
);

/// <summary>What the documents prove, after the evidence check (03 §4). Null: not proven.</summary>
public sealed record ProvenFacts(
    Money? AppraisedValue,
    DateOnly? ValuationDate,
    decimal? FloorAreaM2,
    Money? Noi,
    IReadOnlyList<Money>? TenantRents
);

/// <summary>A check an agent read from a document, after the evidence check.</summary>
public sealed record AgentCheck(string CheckCode, CheckOutcome Outcome, string Detail);

public sealed record ComparableSale(Money Price, decimal FloorAreaM2, DateOnly SoldOn);
