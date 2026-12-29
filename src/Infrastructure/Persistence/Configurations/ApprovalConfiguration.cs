using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class ApprovalConfiguration : IEntityTypeConfiguration<Approval>
{
    public void Configure(EntityTypeBuilder<Approval> builder)
    {
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Id).ValueGeneratedNever();
        builder.Property(a => a.Proposal).HasConversion<string>();
        builder.Property(a => a.RiskLevel).HasConversion<string>();
        builder.Property(a => a.Payload).HasColumnType("jsonb");
        builder.Property(a => a.Edits).HasColumnType("jsonb");

        // Two reviewers click at once: the second UPDATE looks for a Pending row and finds none.
        builder.Property(a => a.Status).HasConversion<string>().IsConcurrencyToken();

        builder.HasIndex(a => new { a.RunId, a.Revision }).IsUnique();
        builder.HasIndex(a => new { a.TenantId, a.Status }); // the inbox

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(a => a.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(a => a.RunId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(a => a.DecidedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
