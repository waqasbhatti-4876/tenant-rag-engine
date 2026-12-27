using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using TenantRag.Api.Auth;

namespace TenantRag.Api.IntegrationTests.Auth;

/// <summary>The demo buttons of the login page (05 §3): a tenant is chosen, never a user.</summary>
public sealed class DemoLoginTests(DemoApiFactory api) : IClassFixture<DemoApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task The_login_page_gets_one_button_per_tenant_but_no_emails()
    {
        var response = await _client.GetAsync("/api/v1/auth/demo-accounts", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("@", json);
        var demo = await response.Content.ReadFromJsonAsync<DemoAccountsResponse>(Ct);
        Assert.Equal(
            [
                new DemoAccountResponse("demo-a", "Tenant A (Testing)"),
                new DemoAccountResponse("demo-b", "Tenant B (Testing)"),
            ],
            demo!.Accounts
        );
        Assert.Empty(demo.MissingKeys);
    }

    [Fact]
    public async Task A_demo_button_signs_in_as_that_tenants_demo_user_without_a_password()
    {
        var response = await DemoLoginAsync("DEMO-A");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(Ct);
        Assert.Equal(DemoApiFactory.UserEmail, login!.User.Email);
        Assert.Equal(DemoApiFactory.TenantName, login.User.Tenant.Name);

        // A normal token: the rest of the Api accepts it.
        using var me = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(me, Ct)).StatusCode);
    }

    [Theory]
    [InlineData("no-such-tenant")] // not in the settings
    [InlineData("demo-b")] // in the settings, but its user does not exist
    public async Task A_tenant_without_a_demo_account_gets_404(string tenantSlug)
    {
        var response = await DemoLoginAsync(tenantSlug);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal("demo_unavailable", problem!.Extensions["code"]?.ToString());
    }

    private Task<HttpResponseMessage> DemoLoginAsync(string tenantSlug) =>
        _client.PostAsJsonAsync("/api/v1/auth/demo-login", new DemoLoginRequest(tenantSlug), Ct);
}
