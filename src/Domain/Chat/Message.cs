using TenantRag.Domain.Common;

namespace TenantRag.Domain.Chat;

/// <summary>A question or an answer in a chat (02 §3).</summary>
public sealed class Message : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public Guid SessionId { get; private set; }
    public MessageRole Role { get; private set; }
    public string Content { get; private set; } = null!;

    /// <summary>The question as the search saw it, when the rewrite changed it ("and in 2023?" → a full question).</summary>
    public string? RewrittenQuery { get; private set; }

    /// <summary>How the question was handled: Lookup, Compare or Chat. Answers only.</summary>
    public string? Route { get; private set; }

    /// <summary>The answer prompt, e.g. answer.v1, so eval scores can be compared across prompt changes. Null when no model wrote the answer.</summary>
    public string? PromptVersion { get; private set; }

    /// <summary>
    /// On an answer: the id the browser gave its question. A retry of the question (same id, after a
    /// dropped connection) gets this answer again instead of a second, paid one (05 §6.1).
    /// </summary>
    public Guid? ClientMessageId { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    private Message() { } // used by EF Core

    public static Message FromUser(
        Guid tenantId,
        Guid sessionId,
        string question,
        string? rewrittenQuery,
        DateTimeOffset now
    )
    {
        var message = Create(
            Guid.CreateVersion7(),
            tenantId,
            sessionId,
            MessageRole.User,
            question,
            now
        );
        message.RewrittenQuery =
            string.IsNullOrWhiteSpace(rewrittenQuery) || rewrittenQuery == question
                ? null
                : rewrittenQuery;
        return message;
    }

    /// <param name="id">The id the browser already has from the stream (done.messageId).</param>
    /// <param name="clientMessageId">The browser's id for the question, when it sent one.</param>
    public static Message FromAssistant(
        Guid id,
        Guid tenantId,
        Guid sessionId,
        string answer,
        string route,
        string? promptVersion,
        DateTimeOffset now,
        Guid? clientMessageId = null
    )
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Id is required.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(route);

        var message = Create(id, tenantId, sessionId, MessageRole.Assistant, answer, now);
        message.Route = route;
        message.PromptVersion = promptVersion;
        message.ClientMessageId = clientMessageId;
        return message;
    }

    private static Message Create(
        Guid id,
        Guid tenantId,
        Guid sessionId,
        MessageRole role,
        string content,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (sessionId == Guid.Empty)
            throw new ArgumentException("Session id is required.", nameof(sessionId));
        ArgumentException.ThrowIfNullOrWhiteSpace(content);

        return new Message
        {
            Id = id,
            TenantId = tenantId,
            SessionId = sessionId,
            Role = role,
            Content = content,
            CreatedAt = now,
        };
    }
}
