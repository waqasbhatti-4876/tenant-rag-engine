using TenantRag.Application.Answers;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Domain.Usage;

namespace TenantRag.Application.Chat;

/// <summary>Chats and what they cost, in the database. The tenant comes from the scope, as everywhere.</summary>
public interface IChatStore
{
    /// <summary>The last messages of one of the user's own chats, oldest first, for the rewrite (04 §2).</summary>
    /// <returns>Null when the user has no chat with this id (also when it is someone else's).</returns>
    Task<IReadOnlyList<ChatTurn>?> LoadHistoryAsync(
        Guid sessionId,
        Guid userId,
        int maxMessages,
        CancellationToken cancellationToken
    );

    /// <summary>Everything one question produced, in one transaction (04 §6).</summary>
    Task SaveAsync(ChatExchange exchange, CancellationToken cancellationToken);
}

/// <summary>One question and what came of it.</summary>
/// <param name="IsNewSession">True for the first question of a chat: the chat is created with it.</param>
/// <param name="Answer">Null when the answer was stopped or failed: then only the paid calls are saved.</param>
/// <param name="Calls">Every paid call, also those of a stopped answer: they count towards the budget.</param>
/// <param name="ClientMessageId">The browser's id for the question: saved with the answer, so a retry finds it.</param>
public sealed record ChatExchange(
    Guid SessionId,
    bool IsNewSession,
    Guid UserId,
    string Question,
    DateTimeOffset AskedAt,
    ChatAnswer? Answer,
    IReadOnlyList<ModelCall> Calls,
    Guid? ClientMessageId = null
);

/// <param name="MessageId">The id the browser already has from the stream.</param>
/// <param name="Text">The answer as saved: markers that point to no source are removed.</param>
/// <param name="CitedSources">The sources the answer cited, each once, in the order they were first cited.</param>
/// <param name="PromptVersion">Null when no model wrote the answer (greeting, nothing found).</param>
public sealed record ChatAnswer(
    Guid MessageId,
    string Text,
    string StandaloneQuery,
    QuestionRoute Route,
    string? PromptVersion,
    IReadOnlyList<Source> CitedSources,
    DateTimeOffset AnsweredAt
);

/// <summary>One paid call to Claude or OpenAI: one llm_calls row.</summary>
public sealed record ModelCall(LlmPurpose Purpose, LlmUsage Usage);
