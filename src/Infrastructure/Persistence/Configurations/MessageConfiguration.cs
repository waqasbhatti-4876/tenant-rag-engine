using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

using TenantRag.Domain.Chat;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> builder)
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).ValueGeneratedNever();
        builder.Property(m => m.Role).HasConversion<string>();

        // Load a conversation in order (02 §5).
        builder.HasIndex(m => new { m.SessionId, m.CreatedAt });

        // A retry finds its answer by the browser's id, and a question is answered once (05 §6.1).
        // Questions have no id: a unique index lets any number of rows be null. No filter, so the
        // index also serves the tenant's foreign key (it replaces the index on tenant_id alone).
        builder.HasIndex(m => new { m.TenantId, m.ClientMessageId }).IsUnique();

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(m => m.TenantId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne<ChatSession>()
            .WithMany()
            .HasForeignKey(m => m.SessionId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
