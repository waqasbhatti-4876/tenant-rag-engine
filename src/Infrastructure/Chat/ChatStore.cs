using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Answers;
using TenantRag.Application.Chat;
using TenantRag.Application.Questions;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Usage;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Chat;

/// <summary>Chats in Postgres. The tenant filter and RLS apply to every query and every insert (ADR-001).</summary>
public sealed class ChatStore(
    AppDbContext db,
    ITenantContext tenantContext,
    TimeProvider timeProvider
) : IChatStore
{
    public async Task<IReadOnlyList<ChatTurn>?> LoadHistoryAsync(
        Guid sessionId,
        Guid userId,
        int maxMessages,
        CancellationToken cancellationToken
    )
    {
        // Same tenant is not enough: a chat belongs to the user who started it.
        var isMine = await db.ChatSessions.AnyAsync(
            s => s.Id == sessionId && s.UserId == userId,
            cancellationToken
        );
        if (!isMine)
            return null;

        var latest = await db
            .Messages.AsNoTracking()
            .Where(m => m.SessionId == sessionId)
            .OrderByDescending(m => m.CreatedAt)
            // Same timestamp: the answer is newer than its question.
            .ThenBy(m => m.Role == MessageRole.User)
            .Take(maxMessages)
            .Select(m => new ChatTurn(m.Role == MessageRole.User, m.Content))
            .ToListAsync(cancellationToken);

        latest.Reverse(); // oldest first, as the conversation went
        return latest;
    }

    public async Task SaveAsync(ChatExchange exchange, CancellationToken cancellationToken)
    {
        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("Saving a chat needs a tenant.");
        Guid? messageId = null;

        if (exchange.Answer is { } answer)
        {
            if (exchange.IsNewSession)
            {
                db.ChatSessions.Add(
                    ChatSession.Start(
                        exchange.SessionId,
                        tenantId,
                        exchange.UserId,
                        exchange.Question,
                        exchange.AskedAt
                    )
                );
            }

            db.Messages.Add(
                Message.FromUser(
                    tenantId,
                    exchange.SessionId,
                    exchange.Question,
                    answer.StandaloneQuery,
                    exchange.AskedAt
                )
            );
            db.Messages.Add(
                Message.FromAssistant(
                    answer.MessageId,
                    tenantId,
                    exchange.SessionId,
                    answer.Text,
                    answer.Route.ToString(),
                    answer.PromptVersion,
                    answer.AnsweredAt,
                    exchange.ClientMessageId
                )
            );

            foreach (var source in answer.CitedSources)
            {
                var citation = Citation.From(source);
                db.MessageCitations.Add(
                    MessageCitation.Create(
                        tenantId,
                        answer.MessageId,
                        source.Number,
                        source.Matches.Count > 0 ? source.Matches[0].ChunkId : null,
                        source.DocumentId,
                        citation.Page,
                        citation.BoundingBoxes
                    )
                );
            }

            messageId = answer.MessageId;
        }

        var now = timeProvider.GetUtcNow();
        foreach (var call in exchange.Calls)
        {
            db.LlmCalls.Add(
                LlmCall.Create(
                    tenantId,
                    call.Purpose,
                    call.Usage.Model,
                    call.Usage.InputTokens,
                    call.Usage.OutputTokens,
                    call.Usage.CostUsd,
                    call.Usage.LatencyMs,
                    now,
                    messageId,
                    call.Usage.CacheReadTokens,
                    call.Usage.CacheWriteTokens,
                    call.Usage.OwnKey
                )
            );
        }

        // One SaveChanges is one transaction: the answer, its citations and its costs, or nothing.

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            // Forget the rows that were not saved, or the next save (the costs only) would try them again.
            db.ChangeTracker.Clear();
            throw;
        }
    }
}
