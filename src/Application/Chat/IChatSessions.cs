using TenantRag.Domain.Chat;
using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Chat;

/// <summary>
/// The user's chats, for the REST endpoints (05 §5): list, show again, delete. A chat belongs to the
/// user who started it: same tenant is not enough.
/// </summary>
public interface IChatSessions
{
    /// <summary>The user's own chats, newest first.</summary>
    Task<IReadOnlyList<ChatSessionSummary>> ListAsync(
        Guid userId,
        int maxSessions,
        CancellationToken cancellationToken
    );

    /// <summary>A whole chat with the sources of each answer, oldest first.</summary>
    /// <returns>Null when the user has no chat with this id (also when it is someone else's).</returns>
    Task<IReadOnlyList<ChatHistoryMessage>?> LoadMessagesAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken
    );

    /// <summary>Deletes the chat with its messages; what it cost stays (07 §7).</summary>
    /// <returns>False when the user has no chat with this id.</returns>
    Task<bool> DeleteAsync(Guid sessionId, Guid userId, CancellationToken cancellationToken);
}

public sealed record ChatSessionSummary(Guid Id, string Title, DateTimeOffset CreatedAt);

/// <param name="Citations">Answers only: the sources [n] the answer cited, by number.</param>
public sealed record ChatHistoryMessage(
    Guid Id,
    MessageRole Role,
    string Content,
    DateTimeOffset CreatedAt,
    IReadOnlyList<SavedCitation> Citations
);

/// <summary>
/// A citation as saved, in the shape of the live one (05 §6.2). Document, file name and snippet are
/// null when the document was deleted: the browser shows "source removed".
/// </summary>
public sealed record SavedCitation(
    int N,
    Guid? DocumentId,
    string? FileName,
    int Page,
    IReadOnlyList<BoundingBox> BoundingBoxes,
    string? Snippet
);
