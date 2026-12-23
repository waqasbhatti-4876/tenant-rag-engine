using TenantRag.Domain.Chunks;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.Chat;

/// <summary>
/// A source [n] that an answer cited, with where to open and highlight the PDF (02 §3).
/// Chunk and document become null when the document is deleted: the answer stays, the source shows as removed.
/// </summary>
public sealed class MessageCitation : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid MessageId { get; private set; }

    /// <summary>The first matching passage (child chunk) of the source.</summary>
    public Guid? ChunkId { get; private set; }
    public Guid? DocumentId { get; private set; }

    /// <summary>The number shown in the answer: [1], [2]…</summary>
    public int Ordinal { get; private set; }

    public int Page { get; private set; }
    public IReadOnlyList<BoundingBox> BoundingBoxes { get; private set; } = [];

    private MessageCitation() { } // used by EF Core

    public static MessageCitation Create(
        Guid tenantId,
        Guid messageId,
        int ordinal,
        Guid? chunkId,
        Guid documentId,
        int page,
        IReadOnlyList<BoundingBox> boundingBoxes
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (messageId == Guid.Empty)
            throw new ArgumentException("Message is required.", nameof(messageId));
        if (documentId == Guid.Empty)
            throw new ArgumentException("Document is required.", nameof(documentId));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ordinal);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);

        return new MessageCitation
        {
            TenantId = tenantId,
            MessageId = messageId,
            Ordinal = ordinal,
            ChunkId = chunkId,
            DocumentId = documentId,
            Page = page,
            BoundingBoxes = boundingBoxes,
        };
    }
}
