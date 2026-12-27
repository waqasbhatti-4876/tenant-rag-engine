using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
    public async Task There_is_no_demo_and_the_login_page_learns_which_key_is_missing()
    {
        using var client = api.CreateClient();

        using var demo = JsonDocument.Parse(
            await client.GetStringAsync("/api/v1/auth/demo-accounts", Ct)
        );
        Assert.Equal(0, demo.RootElement.GetProperty("accounts").GetArrayLength());
        // The name the login page looks for, not a number.
        var missing = Assert.Single(demo.RootElement.GetProperty("missingKeys").EnumerateArray());
        Assert.Equal("OpenAi", missing.GetString());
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
