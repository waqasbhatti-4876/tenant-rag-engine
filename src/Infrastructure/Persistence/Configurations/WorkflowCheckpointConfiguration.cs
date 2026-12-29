using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Agents;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class WorkflowCheckpointConfiguration : IEntityTypeConfiguration<WorkflowCheckpoint>
{
    public void Configure(EntityTypeBuilder<WorkflowCheckpoint> builder)
    {
        builder.HasKey(w => w.Id);
        builder.Property(w => w.Id).ValueGeneratedNever();
        builder.Property(w => w.Ordinal).UseIdentityAlwaysColumn();

        // json, not jsonb: jsonb puts the keys in another order, and then the framework cannot read
        // its own checkpoint (ADR-P2-001).
        builder.Property(w => w.State).HasColumnType("json");

        builder.HasIndex(w => new { w.RunId, w.Ordinal });

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(w => w.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(w => w.RunId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
