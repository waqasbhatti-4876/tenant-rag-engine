using System.Runtime.CompilerServices;
using TenantRag.Application.Evals;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>
/// Claude, played by a script: every question is a lookup, the answer is <see cref="Answer"/>, and the
/// judge gives it 5 and 5.
/// </summary>
public sealed class ScriptedLlm : ILlmClient
{
    public static readonly LlmUsage Usage = new("fake-model", 100, 10, 0, 0, 0.002m, 50);

    public IReadOnlyList<string> Answer { get; set; } = ["The answer [1]."];

    /// <summary>After the answer, wait until the call is cancelled (to test Stop).</summary>
    public bool Hang { get; set; }

    /// <summary>Completes when a hanging answer was cancelled.</summary>
    public TaskCompletionSource Cancelled { get; private set; } = new();

    /// <summary>What the last rewrite saw: the chat so far and the question.</summary>
    public string? LastPlanMessage { get; private set; }

    public void Reset(IReadOnlyList<string> answer, bool hang = false)
    {
        Answer = answer;
        Hang = hang;
        Cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public Task<LlmResult<T>> CompleteJsonAsync<T>(
        string systemPrompt,
        string userMessage,
        CancellationToken cancellationToken
    )
        where T : class, new()
    {
        if (typeof(T) == typeof(JudgeAnswer))
        {
            var verdict = new JudgeAnswer
            {
                Reason = "Supported by [1].",
                Faithfulness = 5,
                Relevance = 5,
            };
            return Task.FromResult(new LlmResult<T>((T)(object)verdict, Usage));
        }

        LastPlanMessage = userMessage;
        var plan = new RouteAnswer
        {
            Route = QuestionRoute.Lookup,
            StandaloneQuery = "the question",
        };
        return Task.FromResult(new LlmResult<T>((T)(object)plan, Usage));
    }

    public async IAsyncEnumerable<LlmStreamItem> StreamAnswerAsync(
        string systemPrompt,
        string userMessage,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        foreach (var piece in Answer)
            yield return new LlmText(piece);

        if (Hang)
        {
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            finally
            {
                Cancelled.TrySetResult();
            }
        }
        yield return new LlmFinished(Usage, true, 900);
    }
}
