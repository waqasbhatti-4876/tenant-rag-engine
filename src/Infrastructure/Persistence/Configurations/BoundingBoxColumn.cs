using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Chunks;

namespace TenantRag.Infrastructure.Persistence.Configurations;

/// <summary>Boxes to highlight, stored as one jsonb column "bboxes" (chunks and message_citations, 02 §3).</summary>
internal static class BoundingBoxColumn
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static PropertyBuilder<IReadOnlyList<BoundingBox>> IsBoundingBoxes(
        this PropertyBuilder<IReadOnlyList<BoundingBox>> property
    ) =>
        property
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
}
