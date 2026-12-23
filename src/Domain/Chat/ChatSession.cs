using TenantRag.Domain.Common;

namespace TenantRag.Domain.Chat;

/// <summary>One conversation of one user. Its title is the start of the first question (02 §3).</summary>
public sealed class ChatSession : Entity, ITenantOwned
{
    public const int MaxTitleLength = 80;

    public Guid TenantId { get; private set; }
    public Guid UserId { get; private set; }
    public string Title { get; private set; } = null!;
    public DateTimeOffset CreatedAt { get; private set; }

    private ChatSession() { } // used by EF Core

    /// <param name="id">Chosen by the caller, so the browser learns it with the first answer.</param>
    public static ChatSession Start(
        Guid id,
        Guid tenantId,
        Guid userId,
        string firstQuestion,
        DateTimeOffset now
    )
    {
        if (id == Guid.Empty)
            throw new ArgumentException("Id is required.", nameof(id));
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));
        if (userId == Guid.Empty)
            throw new ArgumentException("User is required.", nameof(userId));
        ArgumentException.ThrowIfNullOrWhiteSpace(firstQuestion);

        return new ChatSession
        {
            Id = id,
            TenantId = tenantId,
            UserId = userId,
            Title = TitleFrom(firstQuestion),
            CreatedAt = now,
        };
    }

    /// <summary>The question on one line, cut at a word boundary if it is too long.</summary>
    private static string TitleFrom(string question)
    {
        var title = string.Join(
            ' ',
            question.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
        );
        if (title.Length <= MaxTitleLength)
            return title;
        var cut = title[..(MaxTitleLength - 1)];
        var lastSpace = cut.LastIndexOf(' ');
        return (lastSpace > MaxTitleLength / 2 ? cut[..lastSpace] : cut).TrimEnd() + "…";
    }
}
