using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TenantRag.Api.Admin;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Admin;

/// <summary>/admin/api-keys: a tenant's own keys (BYOK). The provider is a fake.</summary>
public sealed class ApiKeysTests(ApiKeysFactory api) : IClassFixture<ApiKeysFactory>
{
    private const string Path = "/api/v1/admin/api-keys";
    private const string Key = "sk-ant-my-very-own-key-1234";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_admin_saves_tests_and_removes_a_key_and_never_sees_it_again()
    {
        var client = await SignInAsync(UserRole.TenantAdmin);

        var saved = await SaveAsync(client, "anthropic", $"  {Key}  "); // copied with spaces
        Assert.Equal(HttpStatusCode.NoContent, saved.StatusCode);

        var body = await client.GetStringAsync(Path, Ct);
        Assert.DoesNotContain("my-very-own", body, StringComparison.Ordinal);
        var status = JsonSerializer.Deserialize<ApiKeysStatus>(body, Json)!;
        Assert.True(status.CanSave);
        Assert.Equal(
            [
                (AiProvider.Anthropic, KeySource.Own, "1234"),
                (AiProvider.OpenAi, KeySource.Shared, null),
            ],
            status.Keys.Select(k => (k.Provider, k.Source, k.LastFour))
        );

        var tested = await client.PostAsync($"{Path}/anthropic/test", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, tested.StatusCode);
        var removed = await client.DeleteAsync($"{Path}/anthropic", Ct);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        await AssertProblemAsync(
            await client.DeleteAsync($"{Path}/anthropic", Ct),
            HttpStatusCode.NotFound,
            "no_key"
        );
    }

    [Theory]
    [InlineData("anthropic", "short", HttpStatusCode.BadRequest, "invalid_key")]
    [InlineData(
        "anthropic",
        "sk-ant-two-lines\r\nX-Evil: header",
        HttpStatusCode.BadRequest,
        "invalid_key"
    )]
    [InlineData("openai", ApiKeysFactory.WrongKey, HttpStatusCode.BadRequest, "key_rejected")]
    [InlineData(
        "openai",
        ApiKeysFactory.OfflineKey,
        HttpStatusCode.ServiceUnavailable,
        "provider_unreachable"
    )]
    [InlineData("7", Key, HttpStatusCode.NotFound, "no_key")]
    public async Task A_key_that_cannot_be_used_is_refused_with_the_reason(
        string provider,
        string key,
        HttpStatusCode status,
        string code
    )
    {
        var client = await SignInAsync(UserRole.TenantAdmin);

        await AssertProblemAsync(await SaveAsync(client, provider, key), status, code);
    }

    [Fact]
    public async Task Other_users_cannot_see_or_change_the_keys()
    {
        var client = await SignInAsync(UserRole.TenantUser);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Path, Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await SaveAsync(client, "anthropic", Key)).StatusCode
        );
    }

    private async Task<HttpClient> SignInAsync(UserRole role)
    {
        var (_, user) = await api.SeedUserAsync(role);
        return await api.CreateClientForAsync(user.Email);
    }

    private static Task<HttpResponseMessage> SaveAsync(
        HttpClient client,
        string provider,
        string key
    ) => client.PutAsJsonAsync($"{Path}/{provider}", new SaveApiKeyRequest(key), Ct);

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode status,
        string code
    )
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal(code, problem!.Extensions["code"]?.ToString());
    }
}

/// <summary>The Api with a master key, and a provider that accepts every key but two.</summary>
public sealed class ApiKeysFactory : ApiFactory
{
    public const string WrongKey = "sk-a-wrong-key-0123456789";
    public const string OfflineKey = "sk-no-connection-0123456789";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("TenantKeys:MasterKey", "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=");
    }

    protected override void ConfigureFakes(IServiceCollection services)
    {
        services.RemoveAll<IAiKeyChecker>();
        services.AddSingleton<IAiKeyChecker, FakeChecker>();
    }

    private sealed class FakeChecker : IAiKeyChecker
    {
        public Task<KeyCheck> CheckAsync(
            AiProvider provider,
            string key,
            CancellationToken cancellationToken
        ) =>
            Task.FromResult(
                key switch
                {
                    WrongKey => KeyCheck.Rejected,
                    OfflineKey => KeyCheck.Unreachable,
                    _ => KeyCheck.Accepted,
                }
            );
    }
}
