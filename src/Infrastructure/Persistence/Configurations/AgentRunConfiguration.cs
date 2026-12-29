using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class AgentRunConfiguration : IEntityTypeConfiguration<AgentRun>
{
    public void Configure(EntityTypeBuilder<AgentRun> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Status).HasConversion<string>();
        builder.Property(a => a.Input).HasColumnType("jsonb");

        // Every UPDATE also says "... AND lease_version = the one I read": of two changes at once,
        // the second changes nothing and EF throws DbUpdateConcurrencyException.
        builder.Property(a => a.LeaseVersion).IsConcurrencyToken();

        // One active run per deal, also when two people click Start at the same moment.
        var active = string.Join(", ", AgentRun.ActiveStatuses.Select(s => $"'{s}'"));
        builder
            .HasIndex(a => a.DealId)
            .HasDatabaseName("ix_agent_runs_one_active_per_deal")
            .IsUnique()
            .HasFilter($"status IN ({active})");
        builder.HasIndex(a => new { a.DealId, a.CreatedAt }); // the runs of a deal, newest first

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(a => a.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<Deal>()
            .WithMany()
            .HasForeignKey(a => a.DealId)
            .OnDelete(DeleteBehavior.Restrict);
        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(a => a.StartedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
