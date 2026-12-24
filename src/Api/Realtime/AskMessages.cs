using System.Diagnostics;
using TenantRag.Application.Chat;
using TenantRag.Application.Questions;

namespace TenantRag.Api.Realtime;

/// <summary>What the browser sends to Ask (05 §6.1).</summary>
/// <param name="SessionId">The chat to continue; null starts a new one (its id comes back in "done").</param>
/// <param name="ClientMessageId">The browser's own id for the question: a retry with the same id gets the saved answer again.</param>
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
            AskDone done => Done(
                messageId,
                seq,
                done.SessionId,
                done.CostUsd,
                done.Route,
                showCost
            ),
            AskError error => new("error", messageId, seq, error),
            _ => throw new UnreachableException($"Unknown event {item.GetType().Name}."),
        };

    /// <summary>
    /// A saved answer, sent again in the events of a live one: all its text in one token, its
    /// citations, and done. For a retry after a dropped connection: it costs nothing (05 §6.1).
    /// </summary>
    public static IEnumerable<AskEnvelope> Replay(SavedAnswer answer, bool showCost)
    {
        var seq = 0;
        yield return new("token", answer.MessageId, ++seq, new AskToken(answer.Text));
        foreach (var citation in answer.Citations)
            yield return new("citation", answer.MessageId, ++seq, citation);
        yield return Done(
            answer.MessageId,
            ++seq,
            answer.SessionId,
            answer.CostUsd,
            answer.Route,
            showCost
        );
    }

    private static AskEnvelope Done(
        Guid messageId,
        int seq,
        Guid sessionId,
        decimal costUsd,
        QuestionRoute route,
        bool showCost
    ) =>
        new(
            "done",
            messageId,
            seq,
            new DoneData(
                messageId,
                sessionId,
                showCost ? costUsd : null,
                route.ToString().ToLowerInvariant()
            )
        );

    private sealed record DoneData(Guid MessageId, Guid SessionId, decimal? CostUsd, string Route);
}
