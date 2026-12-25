using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class GoldenQuestionConfiguration : IEntityTypeConfiguration<GoldenQuestion>
{
    public void Configure(EntityTypeBuilder<GoldenQuestion> builder)
    {
        builder.HasKey(q => q.Id);
        builder.Property(q => q.Id).ValueGeneratedNever();
        builder.Property(q => q.Category).HasConversion<string>();
        // Postgres arrays: int[] and text[] (02 §3).
        builder.PrimitiveCollection(q => q.ExpectedPages);
        builder.PrimitiveCollection(q => q.MustContain);
        builder.PrimitiveCollection(q => q.MustNotContain);

        // A key once per tenant: the import matches the file's questions by it.
        builder.HasIndex(q => new { q.TenantId, q.Key }).IsUnique();

        // A deleted document takes its questions along; importing the file again after uploading
        // it again brings them back.
        builder
            .HasOne<Document>()
            .WithMany()
            .HasForeignKey(q => q.ExpectedDocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(q => q.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
