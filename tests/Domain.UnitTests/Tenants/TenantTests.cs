using TenantRag.Domain.Tenants;

namespace TenantRag.Domain.UnitTests.Tenants;

public class TenantTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_trims_name_and_lowercase_slug()
    {
        var tenant = Tenant.Create("  Acme Relocation  ", " ACME ", 25m, Now);

        Assert.Equal("Acme Relocation", tenant.Name);
        Assert.Equal("acme", tenant.Slug);
        Assert.NotEqual(Guid.Empty, tenant.Id);
    }

    [Fact]
    public void Negative_budget_is_rejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Tenant.Create("Acme", "acme", -1m, Now));
    }
}
