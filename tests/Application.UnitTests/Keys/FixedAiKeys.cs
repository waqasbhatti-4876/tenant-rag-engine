using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;

namespace TenantRag.Application.UnitTests.Keys;

/// <summary>Always the same key.</summary>
internal sealed class FixedAiKeys(string key, bool isOwn = false) : IAiKeys
{
    public IReadOnlyList<AiProvider> MissingSharedKeys => [];

    public Task<AiKey> GetAsync(AiProvider provider, CancellationToken cancellationToken) =>
        Task.FromResult(new AiKey(key, isOwn));

    public Task<bool> PaysForItselfAsync(CancellationToken cancellationToken) =>
        Task.FromResult(isOwn);
}
