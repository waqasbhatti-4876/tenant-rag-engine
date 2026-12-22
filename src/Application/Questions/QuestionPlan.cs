namespace TenantRag.Application.Questions;

/// <summary>How to handle a question (04 §2).</summary>
public enum QuestionRoute
{
    /// <summary>One fact or topic: one search.</summary>
    Lookup,

    /// <summary>Two or more periods, documents or entities: one search per side.</summary>
    Compare,

    /// <summary>Greetings and "what can you do?": no search.</summary>
    Chat,
}

/// <param name="StandaloneQuery">The question, complete without the chat history. Later steps only see this.</param>
/// <param name="SubQueries">2-3 searches for <see cref="QuestionRoute.Compare"/>, otherwise empty.</param>
public sealed record QuestionPlan(
    QuestionRoute Route,
    string StandaloneQuery,
    IReadOnlyList<string> Subqueries
)
{
    /// <summary>What to send to hybrid search: nothing, one query or one per side.</summary>
    public IReadOnlyList<string> Searches =>
        Route switch
        {
            QuestionRoute.Chat => [],
            QuestionRoute.Compare => Subqueries,
            _ => [StandaloneQuery],
        };
}

/// <summary>An earlier message of the same chat.</summary>
public sealed record ChatTurn(bool FromUser, string Text);
