using System.Runtime.CompilerServices;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using TenantRag.Api.Auth;
using TenantRag.Api.RateLimiting;
using TenantRag.Application.Chat;
using TenantRag.Application.Questions;
using TenantRag.Application.Tenancy;

namespace TenantRag.Api.Realtime;

/// <summary>
/// The one SignalR hub, at /hubs/chat (05-api-contracts.md §6): pushes document status to the tenant,
/// and streams the answer to a question back to the user who asked.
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

    /// <summary>
    /// Streams the answer (05 §6.1). The browser's Stop cancels <paramref name="cancellationToken"/>,
    /// which stops the Claude call.
    /// </summary>
    public async IAsyncEnumerable<AskEnvelope> Ask(
        AskRequest request,
        [FromServices] TenantContext tenantContext,
        [FromServices] AskQuestionHandler handler,
        [FromServices] IChatSessions chats,
        [FromServices] RateLimits rateLimits,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        // A hub call does not pass through TenantMiddleware: it gets its own scope, so set the
        // tenant here, from the validated token (never from the request).
        var user = Context.User!;
        tenantContext.SetTenant(user.GetTenantId());

        var input = new AskInput(
            user.GetUserId(),
            request.SessionId,
            Guid.CreateVersion7(),
            request.Text,
            request.ClientMessageId
        );
        var showCost = Policies.TenantAdminRoles.Any(user.IsInRole);
        var seq = 0;
        // Every question counts, also one that is refused later (07 §7).
        if (!rateLimits.TryAsk(user.GetTenantId(), input.UserId))
        {
            var error = new AskError(
                AskError.RateLimited,
                "Too many questions at once. Try again in a minute."
            );
            yield return AskEnvelope.From(error, input.MessageId, ++seq, showCost);
            yield break;
        }

        // A retry after a dropped connection: the server may have finished and saved the answer
        // before it noticed. Then that answer is sent again, instead of a second, paid one.
        if (
            input.ClientMessageId is { } clientMessageId
            && await chats.FindAnswerAsync(clientMessageId, input.UserId, cancellationToken)
                is { } saved
        )
        {
            foreach (var envelope in AskEnvelope.Replay(saved, showCost))
                yield return envelope;
            yield break;
        }

        await foreach (var item in handler.AskAsync(input, cancellationToken))
        {
            yield return AskEnvelope.From(item, input.MessageId, ++seq, showCost);
        }
    }
}
