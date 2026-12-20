using TenantRag.Application.Documents;

namespace TenantRag.Application.Documents;

/// <summary>Sends a status change to the browsers of that tenant (SignalR, in the Api).</summary>
public interface IDocumentStatusBroadcaster
{
    Task BroadcastAsync(DocumentStatusChanged change, CancellationToken cancellationToken);
}
