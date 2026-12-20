using TenantRag.Domain.Chunks;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.UnitTests.Chunks;

public class ChunkTests
{
    private static readonly BoundingBox[] Boxes = [new BoundingBox(1, 72, 100, 450, 60)];

    private static Chunk NewParent() =>
        Chunk.CreateParent(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            0,
            "Eligibility",
            "Parent text",
            400,
            1,
            2,
            Boxes
        );

    [Fact]
    public void Child_inherits_tenant_document_and_heading_from_parent()
    {
        var parent = NewParent();

        var child = Chunk.CreateChild(parent, 0, "Child text", 120, 1, 1, Boxes);

        Assert.Equal(ChunkKind.Child, child.Kind);
        Assert.Equal(parent.TenantId, child.TenantId);
        Assert.Equal(parent.DocumentId, child.DocumentId);
        Assert.Equal(parent.Id, child.ParentId);
        Assert.Equal("Eligibility", child.Heading);
    }

    [Fact]
    public void Child_cannot_be_created_from_a_child()
    {
        var child = Chunk.CreateChild(NewParent(), 0, "Child text", 120, 1, 1, Boxes);

        Assert.Throws<DomainException>(() =>
            Chunk.CreateChild(child, 0, "Grandchild", 50, 1, 1, Boxes)
        );
    }

    [Fact]
    public void Parent_chunk_cannot_get_an_embedding()
    {
        var parent = NewParent();

        Assert.Throws<DomainException>(() =>
            parent.SetEmbedding([0.1f, 0.2f], "text-embedding-3-small")
        );
    }

    [Fact]
    public void Child_chunk_stores_embedding_and_model()
    {
        var child = Chunk.CreateChild(NewParent(), 0, "Child text", 120, 1, 1, Boxes);

        child.SetEmbedding([0.1f, 0.2f], "text-embedding-3-small");

        Assert.Equal(2, child.Embedding!.Length);
        Assert.Equal("text-embedding-3-small", child.EmbeddingModel);
    }

    [Fact]
    public void Page_end_before_page_start_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Chunk.CreateParent(
                Guid.CreateVersion7(),
                Guid.CreateVersion7(),
                0,
                null,
                "text",
                10,
                5,
                3,
                Boxes
            )
        );
    }
}
