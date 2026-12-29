using TenantRag.Domain.Deals;

namespace TenantRag.Domain.UnitTests.Deals;

public class DealPartsTests
{
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly DateOnly SoldOn = new(2025, 6, 1);

    private static PropertySale NewSale(
        Guid? tenantId = null,
        string city = "Rotterdam",
        decimal floorAreaM2 = 1_000m,
        decimal salePrice = 2_600_000m,
        string currency = "USD",
        string address = "1 Quay Street"
    ) =>
        PropertySale.Create(
            tenantId ?? TenantId,
            city,
            PropertyType.Office,
            floorAreaM2,
            salePrice,
            currency,
            SoldOn,
            address
        );

    [Fact]
    public void A_link_keeps_the_deal_the_document_and_the_kind()
    {
        var dealId = Guid.CreateVersion7();
        var documentId = Guid.CreateVersion7();

        var link = DealDocument.Link(TenantId, dealId, documentId, DealDocumentKind.RentRoll);

        Assert.Equal(TenantId, link.TenantId);
        Assert.Equal(dealId, link.DealId);
        Assert.Equal(documentId, link.DocumentId);
        Assert.Equal(DealDocumentKind.RentRoll, link.Kind);
    }

    [Fact]
    public void A_link_needs_all_its_ids()
    {
        var id = Guid.CreateVersion7();
        const DealDocumentKind kind = DealDocumentKind.Kyc;

        Assert.Throws<ArgumentException>(() => DealDocument.Link(Guid.Empty, id, id, kind));
        Assert.Throws<ArgumentException>(() => DealDocument.Link(id, Guid.Empty, id, kind));
        Assert.Throws<ArgumentException>(() => DealDocument.Link(id, id, Guid.Empty, kind));
    }

    [Fact]
    public void A_sale_keeps_its_figures_and_cleans_up_the_text()
    {
        var sale = NewSale(city: " Rotterdam ", currency: "usd", address: " 1 Quay Street ");

        Assert.Equal(TenantId, sale.TenantId);
        Assert.Equal("Rotterdam", sale.City);
        Assert.Equal(PropertyType.Office, sale.PropertyType);
        Assert.Equal(1_000m, sale.FloorAreaM2);
        Assert.Equal(2_600_000m, sale.SalePrice);
        Assert.Equal("USD", sale.Currency);
        Assert.Equal(SoldOn, sale.SoldOn);
        Assert.Equal("1 Quay Street", sale.Address);
    }

    [Fact]
    public void A_sale_that_cannot_be_compared_is_refused()
    {
        Assert.Throws<ArgumentException>(() => NewSale(tenantId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => NewSale(city: " "));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewSale(floorAreaM2: 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => NewSale(salePrice: 0m));
        Assert.Throws<ArgumentException>(() => NewSale(currency: "$"));
        Assert.Throws<ArgumentException>(() => NewSale(address: " "));
    }
}
