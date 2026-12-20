using Microsoft.AspNetCore.SignalR;
using TenantRag.Api.Realtime;
using TenantRag.Application.Documents;

namespace TenantRag.Api.Realtime;

/// <summary>Sends a status change to the connections of that tenant only.</summary>
public sealed class SignalRDocumentStatusBroadcaster(IHubContext<ChatHub> hub)
    : IDocumentStatusBroadcaster
{
    public Task BroadcastAsync(DocumentStatusChanged change, CancellationToken cancellationToken)
    {
        return hub
            .Clients.Group(ChatHub.TenantGroup(change.TenantId))
            .SendAsync(
                ChatHub.DocumentStatusMethod,
                new DocumentStatusMessage(
                    change.DocumentId,
                    change.Status,
                    change.Progress,
                    change.Error
                ),
                cancellationToken
            );
    }
}
