using TenantRag.Domain.Common;

namespace TenantRag.Domain.Tenants;

public sealed class Tenant : Entity
{
    public string Name { get; private set; } = null!;
    public string Slug { get; private set; } = null!;
    public decimal MonthlyBudgetUsd { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Tenant() { } // used by EF Core when loading from the database

    public static Tenant Create(
        string name,
        string slug,
        decimal monthlyBudgetUsd,
        DateTimeOffset now
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentOutOfRangeException.ThrowIfNegative(monthlyBudgetUsd);

        return new Tenant
        {
            Name = name.Trim(),
            Slug = slug.Trim().ToLowerInvariant(),
            MonthlyBudgetUsd = monthlyBudgetUsd,
            CreatedAt = now,
        };
    }
}
