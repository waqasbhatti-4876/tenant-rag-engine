using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

using TenantRag.Api.Auth;

namespace TenantRag.Api.Realtime;

/// <summary>
/// The one SignalR hub, at /hubs/chat (05-api-contracts.md §6). For now it only pushes
/// document status; the streaming Ask method comes in Week 2.
/// </summary>
[Authorize]
public sealed class ChatHub : Hub
{
    public const string Path = "/hubs/chat";

    /// <summary>Client method for status changes (05 §6.3).</summary>
    public const string DocumentStatusMethod = "documentStatus";

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";

    public override async Task OnConnectedAsync()
    {
        // Each connection joins only its own tenant's group, taken from the validated token (01 §6).
        var tenantId = Context.User!.GetTenantId();
        await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        await base.OnConnectedAsync();
    }
}