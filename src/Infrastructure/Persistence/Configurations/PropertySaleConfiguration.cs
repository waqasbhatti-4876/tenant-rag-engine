using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using TenantRag.Domain.Deals;
using TenantRag.Domain.Tenants;

namespace TenantRag.Infrastructure.Persistence.Configurations;

internal sealed class PropertySaleConfiguration : IEntityTypeConfiguration<PropertySale>
{
    public void Configure(EntityTypeBuilder<PropertySale> builder)
    {
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Id).ValueGeneratedNever();
        builder.Property(p => p.PropertyType).HasConversion<string>();
        builder.Property(p => p.FloorAreaM2).HasPrecision(12, 2);
        builder.Property(p => p.SalePrice).HasPrecision(18, 2);
        builder.Property(p => p.Currency).HasMaxLength(3).IsFixedLength();

        // "Offices sold in this city in the last two years."
        builder.HasIndex(p => new
        {
            p.TenantId,
            p.City,
            p.PropertyType,
            p.SoldOn,
        });

        builder
            .HasOne<Tenant>()
            .WithMany()
            .HasForeignKey(p => p.TenantId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
