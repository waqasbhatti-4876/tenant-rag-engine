using TenantRag.Domain.Tenants;

namespace TenantRag.Application.Keys;

/// <summary>
/// Which API key pays for the current tenant's AI calls: its own (BYOK), or else the shared one of
/// whoever runs the app (.env or user-secrets).
/// </summary>
public interface IAiKeys
{
    /// <exception cref="AiKeyException">There is no key, or the saved one cannot be read.</exception>
    Task<AiKey> GetAsync(AiProvider provider, CancellationToken cancellationToken);

    /// <summary>True when the tenant has its own key for every provider: it spends only its own money.</summary>
    Task<bool> PaysForItselfAsync(CancellationToken cancellationToken);

    /// <summary>The providers without a shared key: only tenants with their own can use them.</summary>
    IReadOnlyList<AiProvider> MissingSharedKeys { get; }
}

/// <summary>A class, not a record: a record's ToString would print the key into a log.</summary>
public sealed class AiKey(string value, bool isOwn)
{
    public string Value { get; } = value;

    /// <summary>The tenant's own key, not the shared one.</summary>
    public bool IsOwn { get; } = isOwn;
}

/// <summary>
/// An AI call is impossible because of its key. Trying again does not help; someone has to change the
/// key. The message is safe to show and says who can.
/// </summary>
public sealed class AiKeyException(string message, Exception? inner = null)
    : Exception(message, inner)
{
    public static AiKeyException Missing(AiProvider provider) =>
        new(
            $"Your team has no {Name(provider)} API key yet. An admin can add one in Admin → Settings."
        );

    public static AiKeyException Unreadable(AiProvider provider, Exception? inner) =>
        new(
            $"Your team's {Name(provider)} API key can no longer be read. An admin can save it again in Admin → Settings.",
            inner
        );

    public static AiKeyException Rejected(AiProvider provider, bool isOwn, Exception? inner) =>
        new(
            isOwn
                ? $"{Name(provider)} did not accept your team's API key. An admin can replace it in Admin → Settings."
                : $"{Name(provider)} did not accept the app's shared API key. Whoever runs the app has to replace it.",
            inner
        );

    private static string Name(AiProvider provider) =>
        provider == AiProvider.Anthropic ? "Claude" : "OpenAI";
}
