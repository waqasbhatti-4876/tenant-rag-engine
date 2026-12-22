using System.Globalization;
using System.Text;

using Microsoft.Extensions.Logging;

using TenantRag.Application.Llm;
using TenantRag.Application.Prompts;

namespace TenantRag.Application.Questions;

/// <summary>
/// Step 1 of answering a question: rewrite it so it makes sense on its own, and choose a route (04 §2).
/// If the model is down or slow, the question is searched as typed instead of failing.
/// </summary>
public sealed class QuestionPlanner(
    ILlmClient llm,
    TimeProvider timeProvider,
    ILogger<QuestionPlanner> logger
)
{
    public const string PromptVersion = "route.v1";
    public const int MaxTurns = 6;
    public const int MaxTurnLength = 1_000;
    public const int MaxSubQueries = 3;

    /// <summary>A user is waiting. After this the question goes on without a rewrite.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static readonly string SystemPrompt = PromptFile.Read(PromptVersion);

    /// <returns>The plan, and what the call cost (null when there was no billed answer).</returns>
    public async Task<(QuestionPlan Plan, LlmUsage? Usage)> PlanAsync(
        string question,
        IReadOnlyList<ChatTurn> history,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);

        using var deadline = new CancellationTokenSource(Timeout, timeProvider);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            deadline.Token
        );

        try
        {
            var result = await llm.CompleteJsonAsync<RouteAnswer>(
                SystemPrompt,
                UserMessage(question, history),
                either.Token
            );
            if (result.Value is null)
                logger.LogWarning("The model gave no plan, searching for the question as typed");

            return (ToPlan(result.Value, question), result.Usage);
        }
        // The provider failed, or our deadline passed. NOT when the user pressed Stop.
        catch (Exception ex)
            when (ex is LlmUnavailableException or OperationCanceledException
                && !cancellationToken.IsCancellationRequested
            )
        {
            logger.LogWarning(ex, "Planning failed, searching for the question as typed");
            return (AsTyped(question), null);
        }
    }

    private string UserMessage(string question, IReadOnlyList<ChatTurn> history)
    {
        var message = new StringBuilder("<conversation>\n");
        foreach (var turn in history.TakeLast(MaxTurns))
        {
            var text =
                turn.Text.Length <= MaxTurnLength ? turn.Text : turn.Text[..MaxTurnLength] + "…";
            message.Append(turn.FromUser ? "User: " : "Assistant: ").Append(text).Append('\n');
        }

        var today = timeProvider.GetUtcNow().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        return message
            .Append("</conversation>\n<today>")
            .Append(today)
            .Append("</today>\n<question>")
            .Append(question)
            .Append("</question>")
            .ToString();
    }

    /// <summary>The schema fixes the shape, not the sense: check what the model filled in.</summary>
    private static QuestionPlan ToPlan(RouteAnswer? answer, string question)
    {
        if (answer is null)
            return AsTyped(question);

        var query = string.IsNullOrWhiteSpace(answer.StandaloneQuery.Trim())
            ? question
            : answer.StandaloneQuery.Trim();
        var subQueries = answer
            .SubQueries.Where(q => !string.IsNullOrWhiteSpace(q))
            .Select(q => q.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSubQueries)
            .ToList();

        return answer.Route switch
        {
            QuestionRoute.Chat => new QuestionPlan(QuestionRoute.Chat, query, []),
            // One side is not a comparison: search for the whole question instead.
            QuestionRoute.Compare when subQueries.Count >= 2 => new QuestionPlan(
                QuestionRoute.Compare,
                query,
                subQueries
            ),
            _ => new QuestionPlan(QuestionRoute.Lookup, query, []),
        };
    }

    private static QuestionPlan AsTyped(string question) => new(QuestionRoute.Lookup, question, []);
}
