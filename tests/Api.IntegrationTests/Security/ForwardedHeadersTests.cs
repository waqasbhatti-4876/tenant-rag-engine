using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Api.Auth;
using TenantRag.Api.IntegrationTests.Auth;

namespace TenantRag.Api.IntegrationTests.Security;

/// <summary>
/// Behind Caddy, the login limits count the address in X-Forwarded-For, and only Caddy may set it
/// (09 §3, 08 T6). The demo login allows five per address per minute.
/// </summary>
public sealed class ForwardedHeadersTests(CaddyApiFactory caddy, StrangerApiFactory stranger)
    : IClassFixture<CaddyApiFactory>,
        IClassFixture<StrangerApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Through_Caddy_each_client_address_has_its_own_limit()
    {
        await UseUpTheLimitAsync(caddy, "203.0.113.1");

        Assert.Equal(HttpStatusCode.TooManyRequests, await DemoLoginAsync(caddy, "203.0.113.1"));
        Assert.Equal(HttpStatusCode.OK, await DemoLoginAsync(caddy, "203.0.113.2"));
    }

    [Fact]
    public async Task From_anyone_else_the_header_is_ignored()
    {
        await UseUpTheLimitAsync(stranger, "203.0.113.1");

        // A new address in the header each time would get around the limit if it were believed.
        Assert.Equal(HttpStatusCode.TooManyRequests, await DemoLoginAsync(stranger, "203.0.113.2"));
    }

    private static async Task UseUpTheLimitAsync(ApiFactory api, string clientAddress)
    {
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await DemoLoginAsync(api, clientAddress));
        }
    }

    private static async Task<HttpStatusCode> DemoLoginAsync(ApiFactory api, string clientAddress)
    {
        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/demo-login")
        {
            Content = JsonContent.Create(new DemoLoginRequest("demo-a")),
        };
        request.Headers.Add("X-Forwarded-For", clientAddress);

        using var response = await client.SendAsync(request, Ct);
        return response.StatusCode;
    }
}

/// <summary>The demo Api, with every request arriving from <paramref name="senderAddress"/>.</summary>
public abstract class ProxiedApiFactory(string senderAddress) : DemoApiFactory
{
    /// <summary>Caddy's network in compose.yaml.</summary>
    public const string CaddyNetwork = "172.28.10.0/24";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ReverseProxy:KnownNetworks:0", CaddyNetwork);
    }

    // The test server has no network connection, so a filter in front of the app sets its address.
    protected override void ConfigureFakes(IServiceCollection services) =>
        services.AddSingleton<IStartupFilter>(new SenderAddress(IPAddress.Parse(senderAddress)));

    private sealed class SenderAddress(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
            app =>
            {
                app.Use(
                    (context, nextMiddleware) =>
                    {
                        context.Connection.RemoteIpAddress = address;
                        return nextMiddleware(context);
                    }
                );
                next(app);
            };
    }
}

/// <summary>Requests from Caddy, inside its network.</summary>
public sealed class CaddyApiFactory() : ProxiedApiFactory("172.28.10.10");

/// <summary>Requests from an address outside Caddy's network.</summary>
public sealed class StrangerApiFactory() : ProxiedApiFactory("198.51.100.7");
