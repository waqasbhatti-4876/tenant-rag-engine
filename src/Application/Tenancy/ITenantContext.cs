namespace TenantRag.Application.Tenancy;

public interface ITenantContext
{
    Guid? TenantId { get; }
}
