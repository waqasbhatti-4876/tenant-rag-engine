using TenantRag.Domain.Common;

namespace TenantRag.Domain.Tenants;

/// <summary>Who an API key belongs to.</summary>
public enum AiProvider
{
    Anthropic,
    OpenAi,
}

/// <summary>
/// A tenant's own API key for one provider (BYOK). Only the encrypted key is kept, plus its last four
/// characters so an admin can recognise it.
/// </summary>
public sealed class TenantApiKey : Entity, ITenantOwned
{
    public Guid TenantId { get; private set; }
    public AiProvider Provider { get; private set; }
    public byte[] EncryptedKey { get; private set; } = null!;
    public string LastFour { get; private set; } = null!;
    public DateTimeOffset UpdatedAt { get; private set; }

    private TenantApiKey() { } // used by EF Core

    public static TenantApiKey Create(
        Guid tenantId,
        AiProvider provider,
        byte[] encryptedKey,
        string lastFour,
        DateTimeOffset now
    )
    {
        if (tenantId == Guid.Empty)
            throw new ArgumentException("Tenant is required.", nameof(tenantId));

        var key = new TenantApiKey { TenantId = tenantId, Provider = provider };
        key.Replace(encryptedKey, lastFour, now);
        return key;
    }

    public void Replace(byte[] encryptedKey, string lastFour, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfZero(encryptedKey.Length);
        // More than four characters would give away part of the key.
        ArgumentOutOfRangeException.ThrowIfNotEqual(lastFour.Length, 4);

        EncryptedKey = encryptedKey;
        LastFour = lastFour;
        UpdatedAt = now;
    }
}
