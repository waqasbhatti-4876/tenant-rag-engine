namespace TenantRag.Application.Tenancy;

/// <summary>One per request/job (scoped). Set once, as early as possible, then read-only.</summary>
public sealed class TenantContext : ITenantContext
{
    public Guid? TenantId { get; private set; }

    public void SetTenant(Guid tenantId)
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));

        if (TenantId is { } current && current != tenantId)
        {
            throw new InvalidOperationException(
                "The tenant of this scope is already set and cannot change."
            );
        }

        TenantId = tenantId;
    }
}
