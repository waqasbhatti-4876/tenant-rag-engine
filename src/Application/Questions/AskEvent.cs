using TenantRag.Application.Answers;

namespace TenantRag.Application.Questions;

/// <summary>What happens while a question is answered, in order. The hub sends each one to the browser (05 §6.1).</summary>
public abstract record AskEvent;

/// <summary>A step of the pipeline starts; the UI shows it as progress.</summary>
public sealed record AskStep(string Name) : AskEvent
{
    public const string Rewriting = "rewriting";
    public const string Searching = "searching";
    public const string Reranking = "reranking";
    public const string Answering = "answering";
}

/// <summary>The next words of the answer.</summary>
public sealed record AskToken(string Text) : AskEvent;

/// <summary>The answer cited this source for the first time.</summary>
public sealed record AskCitation(Citation Citation) : AskEvent;

/// <summary>
/// What retrieval found, for the evals (07 §3): sent only when <see cref="AskInput.ReportRetrieval"/>
/// asks for it, never to the browser.
/// </summary>
/// <param name="CandidateIds">Hybrid search's candidates, best first.</param>
/// <param name="BestIds">The children the reranker kept, best first.</param>
/// <param name="Sources">The numbered sources the answer prompt got: a citation [n] above their count is
/// invalid, and the judge reads them (07 §4.2).</param>
public sealed record AskRetrieved(
    IReadOnlyList<Guid> CandidateIds,
    IReadOnlyList<Guid> BestIds,
    IReadOnlyList<Source> Sources
) : AskEvent;

/// <summary>The answer is complete and saved. Always the last event, unless there was an error.</summary>
/// <param name="SessionId">The chat the answer was saved in: the browser sends it with the next question.</param>
/// <param name="CostUsd">Everything this question cost: plan, query embedding and answer.</param>
public sealed record AskDone(Guid SessionId, decimal CostUsd, QuestionRoute Route) : AskEvent;

/// <summary>The answer stopped. The message is safe to show: it never contains exception details.</summary>
public sealed record AskError(string Code, string Message) : AskEvent
{
    public const string InvalidRequest = "invalid_request";
    public const string Internal = "internal";
    public const string RateLimited = "rate_limited";
    public const string BudgetExceeded = "budget_exceeded";

    /// <summary>The demo's daily spending cap over all tenants is reached (07 §7): back tomorrow.</summary>
    public const string DemoPaused = "demo_paused";

    /// <summary>No API key, or the provider refuses it: an admin has to change it (BYOK).</summary>
    public const string ApiKey = "api_key";
}
