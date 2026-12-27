using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class TenantApiKeyConfiguration : IEntityTypeConfiguration<TenantApiKey>
{
    public void Configure(EntityTypeBuilder<TenantApiKey> builder)
    {
        builder.HasKey(k => k.Id);
        builder.Property(k => k.Id).ValueGeneratedNever();
        builder.Property(k => k.Provider).HasConversion<string>();
        builder.Property(k => k.LastFour).HasMaxLength(4);

        // One key per provider.
        builder.HasIndex(k => new { k.TenantId, k.Provider }).IsUnique();

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(k => k.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
