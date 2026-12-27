using TenantRag.Domain.Tenants;

namespace TenantRag.Application.Keys;

/// <summary>What a tenant's admin can do with the tenant's API keys. A key goes in, but never comes back out.</summary>
public interface ITenantApiKeys
{
    Task<ApiKeysStatus> GetStatusAsync(CancellationToken cancellationToken);

    /// <summary>Tries the key with the provider first, so a wrong one is never saved.</summary>
    Task<SaveKeyResult> SaveAsync(
        AiProvider provider,
        string key,
        CancellationToken cancellationToken
    );

    /// <summary>Tries the saved key again. Null when the tenant has none of its own.</summary>
    Task<KeyCheck?> TestAsync(AiProvider provider, CancellationToken cancellationToken);

    /// <returns>False when there was no key to remove.</returns>
    Task<bool> RemoveAsync(AiProvider provider, CancellationToken cancellationToken);
}

/// <summary>Asks a provider whether it accepts a key.</summary>
public interface IAiKeyChecker
{
    Task<KeyCheck> CheckAsync(AiProvider provider, string key, CancellationToken cancellationToken);
}

/// <param name="CanSave">False when the app has no TenantKeys:MasterKey to encrypt keys with.</param>
public sealed record ApiKeysStatus(bool CanSave, IReadOnlyList<ApiKeyStatus> Keys);

/// <param name="LastFour">The end of the tenant's own key; null when it has none.</param>
public sealed record ApiKeyStatus(
    AiProvider Provider,
    KeySource Source,
    string? LastFour,
    DateTimeOffset? UpdatedAt
);

public enum KeySource
{
    /// <summary>The tenant's own key pays.</summary>
    Own,

    /// <summary>The key of whoever runs the app pays.</summary>
    Shared,

    /// <summary>No key: AI is off for this tenant.</summary>
    None,
}

public enum KeyCheck
{
    Accepted,

    /// <summary>Wrong, revoked, or without credit or access to our model.</summary>
    Rejected,

    /// <summary>The provider did not answer, so nobody knows.</summary>
    Unreachable,
}

public enum SaveKeyResult
{
    Saved,
    Rejected,
    Unreachable,

    /// <summary>The app has no master key, so it cannot store keys safely.</summary>
    CannotEncrypt,
}
