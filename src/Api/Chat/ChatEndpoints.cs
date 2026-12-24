using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Chat;

namespace TenantRag.Api.Chat;

/// <summary>
/// The REST part of chat (05 §5): the user's chats, one chat to show again, delete. Questions go
/// through the hub; the first one starts a chat, so there is no endpoint to create one.
/// </summary>
public static class ChatEndpoints
{
    /// <summary>The sessions list shows the newest chats only.</summary>
    public const int MaxSessions = 50;

    public static IEndpointRouteBuilder MapChatEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes.MapGroup("/chat/sessions").WithTags("Chat");

        group.MapGet("/", ListSessionsAsync);

        group
            .MapGet("/{id:guid}/messages", LoadMessagesAsync)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapDelete("/{id:guid}", DeleteAsync).ProducesProblem(StatusCodes.Status404NotFound);

        return routes;
    }

    private static async Task<Ok<IReadOnlyList<ChatSessionSummary>>> ListSessionsAsync(
        ClaimsPrincipal principal,
        IChatSessions chats,
        CancellationToken cancellationToken
    )
    {
        var sessions = await chats.ListAsync(principal.GetUserId(), MaxSessions, cancellationToken);

        return TypedResults.Ok(sessions);
    }

    private static async Task<
        Results<Ok<IReadOnlyList<ChatHistoryMessage>>, ProblemHttpResult>
    > LoadMessagesAsync(
        Guid id,
        ClaimsPrincipal principal,
        IChatSessions chats,
        CancellationToken cancellationToken
    )
    {
        var messages = await chats.LoadMessagesAsync(id, principal.GetUserId(), cancellationToken);

        return messages is null ? ChatNotFound() : TypedResults.Ok(messages);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> DeleteAsync(
        Guid id,
        ClaimsPrincipal principal,
        IChatSessions chats,
        CancellationToken cancellationToken
    )
    {
        var deleted = await chats.DeleteAsync(id, principal.GetUserId(), cancellationToken);

        return deleted ? TypedResults.NoContent() : ChatNotFound();
    }

    // Also for another user's chat: same tenant is not enough, and 404 does not say it exists (05 §1).
    private static ProblemHttpResult ChatNotFound() =>
        TypedResults.Problem(
            title: "Chat not found",
            statusCode: StatusCodes.Status404NotFound,
            detail: "No chat with this id.",
            extensions: new Dictionary<string, object?> { ["code"] = "chat_not_found" }
        );
}
