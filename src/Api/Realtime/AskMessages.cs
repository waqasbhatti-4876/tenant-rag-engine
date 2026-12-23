using System.Diagnostics;
using TenantRag.Application.Questions;

namespace TenantRag.Api.Realtime;

/// <summary>What the browser sends to Ask (05 §6.1).</summary>
/// <param name="SessionId">The chat this question belongs to. Saved with the message (next step).</param>
/// <param name="ClientMessageId">The browser's own id, so a retry is not answered twice (next step).</param>
public sealed record AskRequest(string? Text, Guid? SessionId, Guid? ClientMessageId);

/// <summary>
/// Every event of the stream has this shape: <c>{ type, messageId, seq, data }</c>.
/// <paramref name="Seq"/> grows by 1 per event, so the browser can see a gap and keep the order.
/// </summary>
public sealed record AskEnvelope(string Type, Guid MessageId, int Seq, object Data)
{
    /// <param name="showCost">Admins see what each answer cost; users do not (11 §3).</param>
    public static AskEnvelope From(AskEvent item, Guid messageId, int seq, bool showCost) =>
        item switch
        {
            AskStep step => new("step", messageId, seq, step),
            AskToken token => new("token", messageId, seq, token),
            AskCitation citation => new("citation", messageId, seq, citation.Citation),
            AskDone done => new(
                "done",
                messageId,
                seq,
                new DoneData(
                    messageId,
                    showCost ? done.CostUsd : null,
                    done.Route.ToString().ToLowerInvariant()
                )
            ),
            AskError error => new("error", messageId, seq, error),
            _ => throw new UnreachableException($"Unknown event {item.GetType().Name}."),
        };

    private sealed record DoneData(Guid MessageId, decimal? CostUsd, string Route);
}
