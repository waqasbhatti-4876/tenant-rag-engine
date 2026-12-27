using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using TenantRag.Application.Keys;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Keys;

public sealed class TenantApiKeys(
    AppDbContext db,
    ITenantContext tenantContext,
    KeyCipher cipher,
    IAiKeys keys,
    IAiKeyChecker checker,
    TimeProvider timeProvider,
    ILogger<TenantApiKeys> logger
) : ITenantApiKeys
{
    public async Task<ApiKeysStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var own = await db.TenantApiKeys.AsNoTracking().ToListAsync(cancellationToken);
        var missing = keys.MissingSharedKeys;

        return new ApiKeysStatus(
            cipher.HasMasterKey,
            [
                .. Enum.GetValues<AiProvider>()
                    .Select(provider =>
                    {
                        var key = own.SingleOrDefault(k => k.Provider == provider);
                        var source =
                            key is not null ? KeySource.Own
                            : missing.Contains(provider) ? KeySource.None
                            : KeySource.Shared;
                        return new ApiKeyStatus(provider, source, key?.LastFour, key?.UpdatedAt);
                    }),
            ]
        );
    }

    public async Task<SaveKeyResult> SaveAsync(
        AiProvider provider,
        string key,
        CancellationToken cancellationToken
    )
    {
        if (!cipher.HasMasterKey)
            return SaveKeyResult.CannotEncrypt;

        var tenantId = tenantContext.TenantId
            ?? throw new InvalidOperationException("A tenant is required.");
        var check = await checker.CheckAsync(provider, key, cancellationToken);
        if (check != KeyCheck.Accepted)
        {
            return check == KeyCheck.Rejected ? SaveKeyResult.Rejected : SaveKeyResult.Unreachable;
        }

        var encrypted = cipher.Encrypt(key, tenantId, provider);
        var now = timeProvider.GetUtcNow();
        var saved = await db.TenantApiKeys.SingleOrDefaultAsync(
            k => k.Provider == provider,
            cancellationToken
        );
        if (saved is null)
            db.TenantApiKeys.Add(
                TenantApiKey.Create(tenantId, provider, encrypted, key[^4..], now)
            );
        else
            saved.Replace(encrypted, key[^4..], now);

        await db.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Tenant {TenantId} saved its {Provider} key", tenantId, provider);
        return SaveKeyResult.Saved;
    }

    public async Task<KeyCheck?> TestAsync(AiProvider provider, CancellationToken cancellationToken)
    {
        if (!await db.TenantApiKeys.AnyAsync(k => k.Provider == provider, cancellationToken))
            return null;

        try
        {
            var key = await keys.GetAsync(provider, cancellationToken);
            return await checker.CheckAsync(provider, key.Value, cancellationToken);
        }
        catch (AiKeyException)
        {
            return KeyCheck.Rejected; // it can no longer be read: only saving it again helps
        }
    }

    public async Task<bool> RemoveAsync(AiProvider provider, CancellationToken cancellationToken)
    {
        var removed = await db
            .TenantApiKeys.Where(k => k.Provider == provider)
            .ExecuteDeleteAsync(cancellationToken);
        if (removed > 0)
        {
            logger.LogInformation(
                "Tenant {TenantId} removed its {Provider} key",
                tenantContext.TenantId,
                provider
            );
        }

        return removed > 0;
    }
}
