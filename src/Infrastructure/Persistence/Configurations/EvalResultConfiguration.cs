using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class EvalResultConfiguration : IEntityTypeConfiguration<EvalResult>
{
    public void Configure(EntityTypeBuilder<EvalResult> builder)
    {
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).ValueGeneratedNever();
        builder.Property(r => r.Category).HasConversion<string>();
        builder.Property(r => r.CostUsd).HasPrecision(18, 10);
        // Postgres arrays: uuid[] and text[].
        builder.PrimitiveCollection(r => r.CandidateChunkIds);
        builder.PrimitiveCollection(r => r.BestChunkIds);
        builder.PrimitiveCollection(r => r.FailedChecks);
        builder.PrimitiveCollection(r => r.UnsupportedClaims);

        // A run asks each golden question once: the key finds its result (hand scores, 05 §7).
        builder.HasIndex(r => new { r.RunId, r.Key }).IsUnique();

        builder
            .HasOne<EvalRun>()
            .WithMany()
            .HasForeignKey(r => r.RunId)
            .OnDelete(DeleteBehavior.Cascade);
        // A question taken out of the golden set keeps its old results: they have its key and text.
        builder
            .HasOne<GoldenQuestion>()
            .WithMany()
            .HasForeignKey(r => r.GoldenQuestionId)
            .OnDelete(DeleteBehavior.SetNull);
        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(r => r.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
