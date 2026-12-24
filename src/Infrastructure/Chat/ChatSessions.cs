using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Answers;
using TenantRag.Application.Chat;
using TenantRag.Application.Questions;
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

        var citations = await LoadCitationsAsync(
            messages.Select(m => m.Id).ToList(),
            cancellationToken
        );

        return messages
            .Select(m => new ChatHistoryMessage(
                m.Id,
                m.Role,
                m.Content,
                m.CreatedAt,
                citations[m.Id].ToList()
            ))
            .ToList();
    }

    public async Task<SavedAnswer?> FindAnswerAsync(
        Guid clientMessageId,
        Guid userId,
        CancellationToken cancellationToken
    )
    {
        var answer = await (
            from m in db.Messages.AsNoTracking()
            where m.ClientMessageId == clientMessageId
            join s in db.ChatSessions on m.SessionId equals s.Id
            where s.UserId == userId
            select new
            {
                m.Id,
                m.SessionId,
                m.Content,
                m.Route,
                CostUsd = db.LlmCalls.Where(c => c.MessageId == m.Id).Sum(c => c.CostUsd),
            }
        ).SingleOrDefaultAsync(cancellationToken);
        if (answer is null)
            return null;

        var citations = await LoadCitationsAsync([answer.Id], cancellationToken);
        return new SavedAnswer(
            answer.Id,
            answer.SessionId,
            answer.Content,
            Enum.Parse<QuestionRoute>(answer.Route!),
            answer.CostUsd,
            citations[answer.Id].ToList()
        );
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

    /// <summary>The citations of these answers, in the shape of the live ones, by answer.</summary>
    private async Task<ILookup<Guid, SavedCitation>> LoadCitationsAsync(
        List<Guid> messageIds,
        CancellationToken cancellationToken
    )
    {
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

        return citations.ToLookup(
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
    }
}
