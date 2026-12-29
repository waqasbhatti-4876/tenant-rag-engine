using TenantRag.Domain.Common;

namespace TenantRag.Domain.Deals;

/// <summary>Links an uploaded document to a deal. The document itself stays in the library.</summary>
public sealed class DealDocument : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid DealId { get; private set; }
    public Guid DocumentId { get; private set; }
    public DealDocumentKind Kind { get; private set; }

    private DealDocument() { } // used by EF Core

    public static DealDocument Link(
        Guid tenantId,
        Guid dealId,
        Guid documentId,
        DealDocumentKind kind
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (dealId == Guid.Empty)
            throw new ArgumentException("Deal is required.", nameof(dealId));
        if (documentId == Guid.Empty)
            throw new ArgumentException("Document is required.", nameof(documentId));

        return new DealDocument
        {
            TenantId = tenantId,
            DealId = dealId,
            DocumentId = documentId,
            Kind = kind,
        };
    }
}
