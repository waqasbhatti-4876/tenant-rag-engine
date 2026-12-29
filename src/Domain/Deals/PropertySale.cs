using TenantRag.Domain.Common;

namespace TenantRag.Domain.Deals;

/// <summary>A past sale, used to check a valuation against the market.</summary>
public sealed class PropertySale : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public string City { get; private set; } = null!;
    public PropertyType PropertyType { get; private set; }
    public decimal FloorAreaM2 { get; private set; }
    public decimal SalePrice { get; private set; }
    public string Currency { get; private set; } = null!;
    public DateOnly SoldOn { get; private set; }
    public string Address { get; private set; } = null!;

    private PropertySale() { } // used by EF Core

    public static PropertySale Create(
        Guid tenantId,
        string city,
        PropertyType propertyType,
        decimal floorAreaM2,
        decimal salePrice,
        string currency,
        DateOnly soldOn,
        string address
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        ArgumentException.ThrowIfNullOrWhiteSpace(city);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(floorAreaM2); // we divide by it
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(salePrice);
        ArgumentException.ThrowIfNullOrWhiteSpace(address);

        return new PropertySale
        {
            TenantId = tenantId,
            City = city.Trim(),
            PropertyType = propertyType,
            FloorAreaM2 = floorAreaM2,
            SalePrice = salePrice,
            Currency = CurrencyCode.Normalize(currency),
            SoldOn = soldOn,
            Address = address.Trim(),
        };
    }
}
