using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;

namespace TenantRag.Api.IntegrationTests.Fakes;

/// <summary>Always the same key, without a database.</summary>
public sealed class FixedAiKeys(string key, bool isOwn = false) : IAiKeys
{
    public IReadOnlyList<AiProvider> MissingSharedKeys => [];

    public Task<AiKey> GetAsync(AiProvider provider, CancellationToken cancellationToken) =>
        Task.FromResult(new AiKey(key, isOwn));

    public Task<bool> PaysForItselfAsync(CancellationToken cancellationToken) =>
        Task.FromResult(isOwn);
}
