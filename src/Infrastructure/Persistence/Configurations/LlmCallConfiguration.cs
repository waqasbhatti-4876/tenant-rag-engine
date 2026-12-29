using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Agents;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class LlmCallConfiguration : IEntityTypeConfiguration<LlmCall>
{
    public void Configure(EntityTypeBuilder<LlmCall> builder)
    {
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).ValueGeneratedNever();
        builder.Property(c => c.Purpose).HasConversion<string>();
        // 10 decimals: one embedded question costs about $0.0000002, which 6 decimals would store as 0.
        builder.Property(c => c.CostUsd).HasPrecision(18, 10);

        // "This tenant's spend this month" (budget check) and the cost dashboards.
        builder.HasIndex(c => new { c.TenantId, c.CreatedAt });

        // Deleting a chat or a run keeps what it cost: the budget and the dashboards still count it.
        builder
            .HasOne<Message>()
            .WithMany()
            .HasForeignKey(c => c.MessageId)
            .OnDelete(DeleteBehavior.SetNull);
        builder
            .HasOne<AgentRun>()
            .WithMany()
            .HasForeignKey(c => c.RunId)
            .OnDelete(DeleteBehavior.SetNull);
        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(c => c.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
