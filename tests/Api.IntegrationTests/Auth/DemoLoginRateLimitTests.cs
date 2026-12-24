using System.Net;
using System.Net.Http.Json;
using TenantRag.Api.Auth;

namespace TenantRag.Api.IntegrationTests.Auth;

/// <summary>
/// A class (and Api) of its own: the limit counts per address, and every test client has the
/// same one, so the other demo tests would use up part of the five.
/// </summary>
public sealed class DemoLoginRateLimitTests(DemoApiFactory api) : IClassFixture<DemoApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_sixth_demo_login_in_a_minute_from_one_address_is_refused()
    {
        using var client = api.CreateClient();
        var request = new DemoLoginRequest("demo-a");

        for (var i = 0; i < 5; i++)
        {
            var allowed = await client.PostAsJsonAsync("/api/v1/auth/demo-login", request, Ct);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        var refused = await client.PostAsJsonAsync("/api/v1/auth/demo-login", request, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), refused.Headers.RetryAfter?.Delta);
    }
}
