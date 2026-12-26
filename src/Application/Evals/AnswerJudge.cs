using System.Security;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Answers;
using TenantRag.Application.Llm;
using TenantRag.Application.Prompts;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.Evals;

/// <summary>
/// The LLM judge (07 §4.2): Claude Haiku scores an answer against the sources it was written from. It sees
/// what the answer model saw, never the golden answer, so it can judge live answers too.
/// </summary>
public sealed class AnswerJudge(ILlmClient llm, ILogger<AnswerJudge> logger)
{
    public const string PromptVersion = "judge.v1";

    private static readonly string SystemPrompt = PromptFile.Read(PromptVersion);

    /// <param name="answer">The answer as the user saw it.</param>
    /// <returns>
    /// The verdict (null when the judge gave none, or scores outside 1-5), and what the call cost (null
    /// when nothing was billed: the judge did not answer).
    /// </returns>
    public async Task<(JudgeVerdict? Verdict, LlmUsage? Usage)> JudgeAsync(
        string question,
        IReadOnlyList<Source> sources,
        string answer,
        CancellationToken cancellationToken
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(question);
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(answer);

        try
        {
            var result = await llm.CompleteJsonAsync<JudgeAnswer>(
                SystemPrompt,
                UserMessage(question, sources, answer),
                cancellationToken
            );
            var verdict = ToVerdict(result.Value);
            if (verdict is null)
                logger.LogWarning("The judge gave no usable verdict");

            return (verdict, result.Usage);
        }
        // A missing score is not worth failing the question for: the answer is still checked by code.
        catch (LlmUnavailableException ex)
        {
            logger.LogWarning(ex, "The judge did not answer");
            return (null, null);
        }
    }

    /// <summary>The answer prompt's sources and question, then the answer to judge.</summary>
    public static string UserMessage(
        string question,
        IReadOnlyList<Source> sources,
        string answer
    ) =>
        AnswerPrompt.UserMessage(sources, question)
        + "\n<answer>"
        + SecurityElement.Escape(answer) // an answer cannot close its tag either
        + "</answer>";

    /// <summary>The schema fixes the shape, not the range: check what the model filled in.</summary>
    private static JudgeVerdict? ToVerdict(JudgeAnswer? answer) =>
        answer is null
        || !JudgeVerdict.IsScore(answer.Faithfulness)
        || !JudgeVerdict.IsScore(answer.Relevance)
            ? null
            : new JudgeVerdict(
                answer.Faithfulness,
                answer.Relevance,
                [
                    .. answer
                        .UnsupportedClaims.Where(c => !string.IsNullOrWhiteSpace(c))
                        .Select(c => c.Trim()),
                ],
                answer.Reason.Trim()
            );
}
