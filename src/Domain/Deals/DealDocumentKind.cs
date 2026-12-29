namespace TenantRag.Domain.Deals;

/// <summary>What a document is in the deal, so each agent knows where to look.</summary>
public enum DealDocumentKind
{
    Application,
    Valuation,
    RentRoll,
    Kyc,
    Other,
}
