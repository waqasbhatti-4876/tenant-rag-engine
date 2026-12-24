using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Answers;
using TenantRag.Application.Chat;
using TenantRag.Domain.Chat;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Chat;

/// <summary>Chats in Postgres, read and deleted. The tenant filter and RLS apply to every query (ADR-001).</summary>
public sealed class ChatSessions(AppDbContext db) : IChatSessions
{
    public async Task<IReadOnlyList<ChatSessionSummary>> ListAsync(
        Guid userId,
        int maxSessions,
        CancellationToken cancellationToken
    ) =>
        await db
            .ChatSessions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.CreatedAt)
            .Take(maxSessions)
            .Select(s => new ChatSessionSummary(s.Id, s.Title, s.CreatedAt))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ChatHistoryMessage>?> LoadMessagesAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        var isMine = await db.ChatSessions.AnyAsync(
            s => s.Id == sessionId && s.UserId == userId,
            cancellationToken
        );
        if (!isMine)
            return null;

        var messages = await db
            .Messages.AsNoTracking()
            .Where(m => m.SessionId == sessionId)
            .OrderBy(m => m.CreatedAt)
            // Same timestamp: the question comes before its answer.
            .ThenBy(m => m.Role == MessageRole.Assistant)
            .ToListAsync(cancellationToken);

        var messageIds = messages.Select(m => m.Id).ToList();
        // Left joins: a deleted document leaves the citation with no document and no chunk.
        var citations = await (
            from c in db.MessageCitations.AsNoTracking()
            where messageIds.Contains(c.MessageId)
            join d in db.Documents on c.DocumentId equals (Guid?)d.Id into documents
            from d in documents.DefaultIfEmpty()
            join child in db.Chunks on c.ChunkId equals (Guid?)child.Id into children
            from child in children.DefaultIfEmpty()
            join parent in db.Chunks on child.ParentId equals (Guid?)parent.Id into parents
            from parent in parents.DefaultIfEmpty()
            orderby c.Ordinal
            select new
            {
                c.MessageId,
                c.Ordinal,
                c.DocumentId,
                FileName = d == null ? null : d.FileName,
                c.Page,
                c.BoundingBoxes,
                // One character more than the snippet, so SnippetOf knows the section goes on.
                SectionStart = parent == null
                    ? null
                    : parent.Content.Substring(0, Citation.SnippetLength + 1),
            }
        ).ToListAsync(cancellationToken);

        var byMessage = citations.ToLookup(
            c => c.MessageId,
            c => new SavedCitation(
                c.Ordinal,
                c.DocumentId,
                c.FileName,
                c.Page,
                c.BoundingBoxes,
                c.SectionStart is null ? null : Citation.SnippetOf(c.SectionStart)
            )
        );

        return messages
            .Select(m => new ChatHistoryMessage(
                m.Id,
                m.Role,
                m.Content,
                m.CreatedAt,
                byMessage[m.Id].ToList()
            ))
            .ToList();
    }

    public async Task<bool> DeleteAsync(
        Guid sessionId,
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        // Messages and citations go with the chat (cascade); its llm_calls stay, with no message.
        var deleted = await db
            .ChatSessions.Where(s => s.Id == sessionId && s.UserId == userId)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted > 0;
    }
}
