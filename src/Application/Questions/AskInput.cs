namespace TenantRag.Application.Questions;

/// <summary>One question, as the hub received it.</summary>
/// <param name="UserId">From the validated token, never from the request.</param>
/// <param name="SessionId">The chat to continue; null starts a new chat.</param>
/// <param name="MessageId">The answer's id: the browser gets it with every event, and it is saved under it.</param>
/// <param name="ClientMessageId">The browser's id for the question, saved with the answer (05 §6.1).</param>
public sealed record AskInput(
    Guid UserId,
    Guid? SessionId,
    Guid MessageId,
    string? Text,
    Guid? ClientMessageId = null,
    /// <param name="ReportRetrieval">Evals only: also send <see cref="AskRetrieved"/>. The chat never asks for it.</param>
    bool ReportRetrieval = false
);
