using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Audit;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class AuditEntryConfiguration : IEntityTypeConfiguration<AuditEntry>
{
    public void Configure(EntityTypeBuilder<AuditEntry> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.ActorType).HasConversion<string>();
        builder.Property(a => a.Action).HasConversion<string>();
        builder.Property(a => a.Data).HasColumnType("jsonb");

        builder.HasIndex(a => new { a.TenantId, a.OccurredAt });

        // No foreign keys to the deal, run or approval: the log outlives them. Restrict: deleting a
        // tenant must not delete its log.

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(a => a.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
