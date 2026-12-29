using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class DealConfiguration : IEntityTypeConfiguration<Deal>
{
    public void Configure(EntityTypeBuilder<Deal> builder)
    {
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).ValueGeneratedNever();
        builder.Property(d => d.Status).HasConversion<string>();
        builder.Property(d => d.PropertyType).HasConversion<string>();
        builder.Property(d => d.FloorAreaM2).HasPrecision(12, 2);
        builder.Property(d => d.PurchasePrice).HasPrecision(18, 2);
        builder.Property(d => d.LoanAmount).HasPrecision(18, 2);
        builder.Property(d => d.StatedNoi).HasPrecision(18, 2);
        builder.Property(d => d.Currency).HasMaxLength(3).IsFixedLength();
        builder.Property(d => d.AnnualRate).HasPrecision(7, 5);

        // Postgres changes xmin with every update of a row. Of two people who change a deal at once,
        // or change it while a run starts, only the first save works. It is not a column of ours.
        builder.Property<uint>("Version").IsRowVersion();

        builder.HasIndex(d => new { d.TenantId, d.Reference }).IsUnique();

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(d => d.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
        builder
            .HasOne<User>()
            .WithMany()
            .HasForeignKey(d => d.CreatedBy)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
