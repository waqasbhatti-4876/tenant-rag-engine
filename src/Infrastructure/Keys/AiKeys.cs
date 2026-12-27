using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.Llm;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Keys;

/// <summary>
/// The tenant's own key first, then the shared one. Read for every call, so a saved or removed key
/// counts at once. The tenant filter and RLS limit the query to the current tenant.
/// </summary>
public sealed class AiKeys(
    AppDbContext db,
    KeyCipher cipher,
    IOptions<AnthropicOptions> anthropic,
    IOptions<OpenAiOptions> openAi
) : IAiKeys
{
    private static readonly AiProvider[] Providers = Enum.GetValues<AiProvider>();

    public IReadOnlyList<AiProvider> MissingSharedKeys =>
        [.. Providers.Where(p => string.IsNullOrWhiteSpace(SharedKey(p)))];

    public async Task<AiKey> GetAsync(AiProvider provider, CancellationToken cancellationToken)
    {
        var own = await db
            .TenantApiKeys.AsNoTracking()
            .SingleOrDefaultAsync(k => k.Provider == provider, cancellationToken);
        if (own is null)
        {
            var shared = SharedKey(provider);
            return string.IsNullOrWhiteSpace(shared)
                ? throw AiKeyException.Missing(provider)
                : new AiKey(shared, isOwn: false);
        }

        try
        {
            return new AiKey(
                cipher.Decrypt(own.EncryptedKey, own.TenantId, own.Provider),
                isOwn: true
            );
        }
        catch (CryptographicException ex)
        {
            // Not the shared key instead: the tenant chose to pay, so nobody else silently does.
            throw AiKeyException.Unreadable(provider, ex);
        }
    }

    public async Task<bool> PaysForItselfAsync(CancellationToken cancellationToken) =>
        await db.TenantApiKeys.CountAsync(cancellationToken) == Providers.Length;

    private string SharedKey(AiProvider provider) =>
        provider == AiProvider.Anthropic ? anthropic.Value.ApiKey : openAi.Value.ApiKey;
}
