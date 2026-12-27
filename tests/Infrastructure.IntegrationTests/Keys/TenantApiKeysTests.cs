using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Keys;
using TenantRag.Infrastructure.Llm;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Keys;

/// <summary>Saving and choosing keys against a real Postgres (with RLS); only the provider is a fake.</summary>
public sealed class TenantApiKeysTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private const string OwnKey = "sk-ant-the-tenants-own-key-1234";
    private const string SharedKey = "the-shared-key";
    private static readonly string MasterKey = NewMasterKey();

    private readonly FakeChecker _checker = new();
    private string _masterKey = MasterKey;
    private string _sharedOpenAiKey = SharedKey;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_tenant_pays_with_its_own_key_and_the_others_with_the_shared_one()
    {
        var acme = await SeedTenantAsync();
        var globex = await SeedTenantAsync();

        await SaveAsync(acme, OwnKey);

        var own = await GetKeyAsync(acme);
        Assert.Equal((OwnKey, true), (own.Value, own.IsOwn));
        var shared = await GetKeyAsync(globex);
        Assert.Equal((SharedKey, false), (shared.Value, shared.IsOwn));
        // Only this provider: the tenant's embeddings still use the shared key.
        Assert.False((await GetKeyAsync(acme, AiProvider.OpenAi)).IsOwn);
    }

    [Fact]
    public async Task The_database_holds_the_key_encrypted_and_only_its_last_four_characters()
    {
        var tenant = await SeedTenantAsync();

        await SaveAsync(tenant, OwnKey);

        await using var migrator = db.CreateMigrationContext();
        var row = await migrator
            .TenantApiKeys.IgnoreQueryFilters()
            .SingleAsync(k => k.TenantId == tenant, Ct);
        Assert.DoesNotContain(
            "tenants-own",
            Encoding.UTF8.GetString(row.EncryptedKey),
            StringComparison.Ordinal
        );
        Assert.Equal("1234", row.LastFour);
    }

    [Fact]
    public async Task Saving_again_replaces_the_key_and_removing_it_goes_back_to_the_shared_one()
    {
        var tenant = await SeedTenantAsync();
        await SaveAsync(tenant, OwnKey);

        await SaveAsync(tenant, "sk-ant-a-second-key-5678");
        Assert.Equal("sk-ant-a-second-key-5678", (await GetKeyAsync(tenant)).Value);
        Assert.Equal((KeySource.Own, "5678"), await StatusAsync(tenant));

        Assert.True(await WithKeysAsync(tenant, k => k.RemoveAsync(AiProvider.Anthropic, Ct)));
        Assert.Equal(SharedKey, (await GetKeyAsync(tenant)).Value);
        Assert.Equal((KeySource.Shared, null), await StatusAsync(tenant));
        Assert.False(await WithKeysAsync(tenant, k => k.RemoveAsync(AiProvider.Anthropic, Ct)));
    }

    [Theory]
    [InlineData(KeyCheck.Rejected, SaveKeyResult.Rejected)]
    [InlineData(KeyCheck.Unreachable, SaveKeyResult.Unreachable)]
    public async Task A_key_the_provider_does_not_accept_is_not_saved(
        KeyCheck check,
        SaveKeyResult expected
    )
    {
        var tenant = await SeedTenantAsync();
        await SaveAsync(tenant, OwnKey);
        _checker.Result = check;

        var result = await WithKeysAsync(tenant, k =>
            k.SaveAsync(AiProvider.Anthropic, "sk-ant-a-wrong-key-0000", Ct)
        );

        Assert.Equal(expected, result);
        Assert.Equal(OwnKey, (await GetKeyAsync(tenant)).Value); // the old one still works
    }

    [Fact]
    public async Task Without_a_master_key_nothing_is_saved()
    {
        var tenant = await SeedTenantAsync();
        _masterKey = "";

        var result = await WithKeysAsync(tenant, k =>
            k.SaveAsync(AiProvider.Anthropic, OwnKey, Ct)
        );

        Assert.Equal(SaveKeyResult.CannotEncrypt, result);
        Assert.False((await WithKeysAsync(tenant, k => k.GetStatusAsync(Ct))).CanSave);
        Assert.False((await GetKeyAsync(tenant)).IsOwn);
    }

    [Fact]
    public async Task An_unreadable_key_is_an_error_and_never_falls_back_to_the_shared_one()
    {
        var tenant = await SeedTenantAsync();
        await SaveAsync(tenant, OwnKey);
        _masterKey = NewMasterKey();

        var error = await Assert.ThrowsAsync<AiKeyException>(() => GetKeyAsync(tenant));

        Assert.Contains("save it again", error.Message, StringComparison.Ordinal);
        Assert.Equal(
            KeyCheck.Rejected,
            await WithKeysAsync(tenant, k => k.TestAsync(AiProvider.Anthropic, Ct))
        );
    }

    [Fact]
    public async Task Without_any_key_the_message_says_what_to_do()
    {
        var tenant = await SeedTenantAsync();
        _sharedOpenAiKey = "";

        var error = await Assert.ThrowsAsync<AiKeyException>(() =>
            GetKeyAsync(tenant, AiProvider.OpenAi)
        );

        Assert.Contains("no OpenAI API key", error.Message, StringComparison.Ordinal);
        Assert.Equal((KeySource.None, null), await StatusAsync(tenant, AiProvider.OpenAi));
    }

    [Fact]
    public async Task Testing_tries_the_saved_key()
    {
        var tenant = await SeedTenantAsync();
        Assert.Null(await WithKeysAsync(tenant, k => k.TestAsync(AiProvider.Anthropic, Ct)));
        await SaveAsync(tenant, OwnKey);
        _checker.Tried.Clear();

        var check = await WithKeysAsync(tenant, k => k.TestAsync(AiProvider.Anthropic, Ct));

        Assert.Equal(KeyCheck.Accepted, check);
        Assert.Equal([OwnKey], _checker.Tried);
    }

    [Fact]
    public async Task A_tenant_pays_for_itself_only_with_a_key_for_every_provider()
    {
        var tenant = await SeedTenantAsync();
        await SaveAsync(tenant, OwnKey);
        Assert.False(await PaysForItselfAsync(tenant));

        await SaveAsync(tenant, "sk-an-openai-key-of-its-own", AiProvider.OpenAi);
        Assert.True(await PaysForItselfAsync(tenant));
    }

    private Task<SaveKeyResult> SaveAsync(
        Guid tenantId,
        string key,
        AiProvider provider = AiProvider.Anthropic
    ) => WithKeysAsync(tenantId, k => k.SaveAsync(provider, key, Ct));

    private async Task<(KeySource, string?)> StatusAsync(
        Guid tenantId,
        AiProvider provider = AiProvider.Anthropic
    )
    {
        var status = await WithKeysAsync(tenantId, k => k.GetStatusAsync(Ct));
        var key = Assert.Single(status.Keys, k => k.Provider == provider);
        return (key.Source, key.LastFour);
    }

    private async Task<AiKey> GetKeyAsync(Guid tenantId, AiProvider provider = AiProvider.Anthropic)
    {
        await using var scope = db.CreateScope(tenantId);
        return await Keys(scope).GetAsync(provider, Ct);
    }

    private async Task<bool> PaysForItselfAsync(Guid tenantId)
    {
        await using var scope = db.CreateScope(tenantId);
        return await Keys(scope).PaysForItselfAsync(Ct);
    }

    /// <summary>One request of this tenant, as app_user.</summary>
    private async Task<T> WithKeysAsync<T>(Guid tenantId, Func<ITenantApiKeys, Task<T>> act)
    {
        await using var scope = db.CreateScope(tenantId);
        return await act(
            new TenantApiKeys(
                scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                scope.ServiceProvider.GetRequiredService<ITenantContext>(),
                Cipher(),
                Keys(scope),
                _checker,
                TimeProvider.System,
                NullLogger<TenantApiKeys>.Instance
            )
        );
    }

    private AiKeys Keys(AsyncServiceScope scope) =>
        new(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            Cipher(),
            Options.Create(new AnthropicOptions { ApiKey = SharedKey }),
            Options.Create(new OpenAiOptions { ApiKey = _sharedOpenAiKey })
        );

    private KeyCipher Cipher() =>
        new(Options.Create(new TenantKeysOptions { MasterKey = _masterKey }));

    private static string NewMasterKey() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(KeyCipher.MasterKeyBytes));

    private async Task<Guid> SeedTenantAsync()
    {
        var tenant = Tenant.Create(
            "Tenant",
            $"t-{Guid.CreateVersion7():N}",
            10m,
            DateTimeOffset.UtcNow
        );
        await using var migrator = db.CreateMigrationContext();
        migrator.Add(tenant);
        await migrator.SaveChangesAsync(Ct);
        return tenant.Id;
    }

    private sealed class FakeChecker : IAiKeyChecker
    {
        public KeyCheck Result { get; set; } = KeyCheck.Accepted;
        public List<string> Tried { get; } = [];

        public Task<KeyCheck> CheckAsync(
            AiProvider provider,
            string key,
            CancellationToken cancellationToken
        )
        {
            Tried.Add(key);
            return Task.FromResult(Result);
        }
    }
}
