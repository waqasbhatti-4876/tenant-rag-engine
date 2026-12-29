using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class FindingConfiguration : IEntityTypeConfiguration<Finding>
{
    public void Configure(EntityTypeBuilder<Finding> builder)
    {
        builder.HasKey(f => f.Id);
        builder.Property(f => f.Id).ValueGeneratedNever();
        builder.Property(f => f.Result).HasConversion<string>();
        builder.Property(f => f.Severity).HasConversion<string>();
        builder.Property(f => f.BoundingBoxes).IsBoundingBoxes();

        // One answer per check: a repeated step cannot add its findings twice.
        builder
            .HasIndex(f => new
            {
                f.RunId,
                f.Revision,
                f.CheckCode,
            })
            .IsUnique();

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(f => f.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(f => f.RunId)
            .OnDelete(DeleteBehavior.Cascade);

        // A deleted document keeps the finding and its quote, as for citations.
        builder
            .HasOne<Chunk>()
            .WithMany()
            .HasForeignKey(f => f.ChunkId)
            .OnDelete(DeleteBehavior.SetNull);
        builder
            .HasOne<Document>()
            .WithMany()
            .HasForeignKey(f => f.DocumentId)
            .OnDelete(DeleteBehavior.SetNull);
    }
}
