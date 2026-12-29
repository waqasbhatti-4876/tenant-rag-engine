using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class DealDecisionConfiguration : IEntityTypeConfiguration<DealDecision>
{
    public void Configure(EntityTypeBuilder<DealDecision> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Decision).HasConversion<string>();
        builder.Property(d => d.Payload).HasColumnType("jsonb");

        // However often the action is repeated, an approval leads to one decision.
        builder.HasIndex(d => d.ApprovalId).IsUnique();

        // Restrict everywhere: deleting something else must never delete a decision with it.

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(d => d.TenantId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .HasOne<Deal>()
            .WithMany()
            .HasForeignKey(d => d.DealId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(d => d.RunId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .HasOne<Approval>()
            .WithMany()
            .HasForeignKey(d => d.ApprovalId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(d => d.ApprovedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
