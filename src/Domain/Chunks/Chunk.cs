using TenantRag.Domain.Common;

namespace TenantRag.Domain.Chunks;

public sealed class Chunk : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid DocumentId { get; private set; }
    public Guid? ParentId { get; private set; }
    public ChunkKind Kind { get; private set; }
    public int Ordinal { get; private set; }
    public string? Heading { get; private set; }
    public string Content { get; private set; } = null!;
    public int TokenCount { get; private set; }
    public int PageStart { get; private set; }
    public int PageEnd { get; private set; }
    public IReadOnlyList<BoundingBox> BoundingBoxes { get; private set; } = [];
    public float[]? Embedding { get; private set; }
    public string? EmbeddingModel { get; private set; }

    private Chunk() { } //used by EF Core

    public static Chunk CreateParent(
        Guid tenantId,
        Guid documentId,
        int ordinal,
        string? heading,
        string content,
        int tokenCount,
        int pageStart,
        int pageEnd,
        IReadOnlyList<BoundingBox> boundingBoxes
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (documentId == Guid.Empty)
            throw new ArgumentException("Document is required.", nameof(documentId));

        var chunk = new Chunk
        {
            TenantId = tenantId,
            DocumentId = documentId,
            Kind = ChunkKind.Parent,
            Heading = heading,
        };
        chunk.SetContent(ordinal, content, tokenCount, pageStart, pageEnd, boundingBoxes);
        return chunk;
    }

    /// <summary>A child always inherits tenant, document and heading from its parent.</summary>
    public static Chunk CreateChild(
        Chunk parent,
        int ordinal,
        string content,
        int tokenCount,
        int pageStart,
        int pageEnd,
        IReadOnlyList<BoundingBox> boundingBoxes
    )
    {
        ArgumentNullException.ThrowIfNull(parent);
        if (parent.Kind != ChunkKind.Parent)
            throw new DomainException("A child needs a parent chunk.");

        var chunk = new Chunk
        {
            TenantId = parent.TenantId,
            DocumentId = parent.DocumentId,
            ParentId = parent.Id,
            Kind = ChunkKind.Child,
            Heading = parent.Heading,
        };
        chunk.SetContent(ordinal, content, tokenCount, pageStart, pageEnd, boundingBoxes);
        return chunk;
    }

    /// <summary>Only child chunks are searched by vector, so only they get an embedding (ADR-002).</summary>
    public void SetEmbedding(float[] embedding, string model)
    {
        if (Kind != ChunkKind.Child)
            throw new DomainException("Only child chunks are embedded.");
        ArgumentNullException.ThrowIfNull(embedding);
        if (embedding.Length == 0)
            throw new ArgumentException("Embedding is empty.", nameof(embedding));
        ArgumentException.ThrowIfNullOrWhiteSpace(model);

        Embedding = embedding;
        EmbeddingModel = model;
    }

    private void SetContent(
        int ordinal,
        string content,
        int tokenCount,
        int pageStart,
        int pageEnd,
        IReadOnlyList<BoundingBox> boundingBoxes
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentException.ThrowIfNullOrWhiteSpace(content);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(tokenCount);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(pageStart);
        ArgumentOutOfRangeException.ThrowIfLessThan(pageEnd, pageStart);
        ArgumentNullException.ThrowIfNull(boundingBoxes);

        Ordinal = ordinal;
        Content = content;
        TokenCount = tokenCount;
        PageStart = pageStart;
        PageEnd = pageEnd;
        BoundingBoxes = boundingBoxes;
    }
}
