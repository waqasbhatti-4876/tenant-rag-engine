using TenantRag.Application.Questions;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Chunks;

namespace TenantRag.Application.Chat;

/// <summary>
/// The user's saved chats: for the REST endpoints (05 §5), list, show again, delete; and for a retry
/// of a question (05 §6.1). A chat belongs to the user who started it: same tenant is not enough.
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

    /// <summary>
    /// The saved answer to a question the browser asks again with the same clientMessageId (a retry
    /// after a dropped connection, 05 §6.1).
    /// </summary>
    /// <returns>Null when there is none: the first try was stopped or failed, or the id is someone else's.</returns>
    Task<SavedAnswer?> FindAnswerAsync(
        Guid clientMessageId,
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

/// <summary>An answer as saved, with what it cost when it was asked the first time.</summary>
public sealed record SavedAnswer(
    Guid MessageId,
    Guid SessionId,
    string Text,
    QuestionRoute Route,
    decimal CostUsd,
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
