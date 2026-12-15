using System.Text.Json;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using NpgsqlTypes;

using Pgvector;

using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class ChunkConfiguration : IEntityTypeConfiguration<Chunk>
{
    public const int EmbeddingDimensions = 1536;

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<Chunk> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Kind).HasConversion<string>();

        builder
            .Property(c => c.BoundingBoxes)
            .HasColumnName("bboxes")
            .HasColumnType("jsonb")
            .HasConversion(
                v => JsonSerializer.Serialize(v, JsonOptions),
                v =>
                    JsonSerializer.Deserialize<List<BoundingBox>>(v, JsonOptions)
                    ?? new List<BoundingBox>(),
                new ValueComparer<IReadOnlyList<BoundingBox>>(
                    (a, b) => a!.SequenceEqual(b!),
                    v => v.Aggregate(0, (hash, box) => HashCode.Combine(hash, box)),
                    v => v.ToList()
                )
            );

        builder
            .Property(c => c.Embedding)
            .HasColumnType($"vector({EmbeddingDimensions})")
            .HasConversion(
                v => new Vector(v),
                v => v.ToArray(),
                new ValueComparer<float[]>(
                    (a, b) => a!.SequenceEqual(b!),
                    v => v.Aggregate(0, (hash, box) => HashCode.Combine(hash, box)),
                    v => v.ToArray()
                )
            );

        builder
            .Property<NpgsqlTsVector>("ContentTsv")
            .HasComputedColumnSql("to_tsvector('english', content)", stored: true);

        builder.HasIndex(c => c.Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops");
        builder.HasIndex("ContentTsv").HasMethod("gin");
        builder.HasIndex(c => c.TenantId);
        builder.HasIndex(c => c.DocumentId);

        builder
            .HasOne<Document>()
            .WithMany()
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<Chunk>()
            .WithMany()
            .HasForeignKey(c => c.ParentId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
