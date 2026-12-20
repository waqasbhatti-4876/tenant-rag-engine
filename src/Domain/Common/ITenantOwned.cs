namespace TenantRag.Domain.Common;

public interface ITenantOwned
{
    Guid TenantId { get; }
}
