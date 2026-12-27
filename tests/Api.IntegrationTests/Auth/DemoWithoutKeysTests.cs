using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using TenantRag.Api.Auth;

namespace TenantRag.Api.IntegrationTests.Auth;

/// <summary>
/// The demo tenants ask with the shared API keys. Without them the Api still starts (tenants may bring
/// their own), but it does not offer the demo.
/// </summary>
public sealed class DemoWithoutKeysTests(NoSharedKeyApiFactory api)
    : IClassFixture<NoSharedKeyApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task There_are_no_demo_buttons_and_no_demo_logins()
    {
        using var client = api.CreateClient();

        Assert.Empty(
            (
                await client.GetFromJsonAsync<DemoAccountResponse[]>(
                    "/api/v1/auth/demo-accounts",
                    Ct
                )
            )!
        );
        var login = await client.PostAsJsonAsync(
            "/api/v1/auth/demo-login",
            new DemoLoginRequest("demo-a"),
            Ct
        );
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }
}

/// <summary>The demo is on, but one of the two shared keys is missing.</summary>
public sealed class NoSharedKeyApiFactory : DemoApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("OpenAI:ApiKey", "");
    }
}
