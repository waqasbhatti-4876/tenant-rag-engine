using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc;
using TenantRag.Api.Auth;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Auth;

public sealed class AuthEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    public static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = api.CreateClient();

    [Fact]
    public async Task Login_with_valid_credentials_returns_a_token_and_the_user()
    {
        var (tenant, user) = await api.SeedUserAsync();

        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(user.Email.ToUpperInvariant(), ApiFactory.Password),
            Ct
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<LoginResponse>(Ct);
        Assert.False(string.IsNullOrWhiteSpace(body!.AccessToken));
        Assert.Equal(3600, body.ExpiresIn);
        Assert.Equal(user.Id, body.User.Id);
        Assert.Equal(tenant.Id, body.User.Tenant.Id);
    }

    [Fact]
    public async Task Me_return_the_signed_in_user_and_tenant()
    {
        var (tenant, user) = await api.SeedUserAsync(Domain.Users.UserRole.TenantAdmin);
        var token = await LoginAsync(user.Email);

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await _client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var me = await response.Content.ReadFromJsonAsync<UserResponse>(Ct);
        Assert.Equal(user.Email, me!.Email);
        Assert.Equal("TenantAdmin", me.Role);
        Assert.Equal(tenant.Name, me.Tenant.Name);
    }

    [Fact]
    public async Task Me_without_a_token_returns_401()
    {
        var response = await _client.GetAsync("/api/v1/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Wrong_password_and_unknown_email_get_the_same_401()
    {
        var (_, user) = await api.SeedUserAsync();

        var wrongPassword = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(user.Email, "wrong-password"),
            Ct
        );
        var unknownEmail = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("nobody@test.demo", "wrong-password"),
            Ct
        );

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        var first = await wrongPassword.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        var second = await unknownEmail.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal(first!.Title, second!.Title);
    }

    [Fact]
    public async Task The_sixth_login_in_a_minute_is_refused_even_with_the_right_password()
    {
        var (_, user) = await api.SeedUserAsync();
        for (var i = 0; i < 5; i++)
        {
            var guess = await PostLoginAsync(user.Email, "wrong-password");
            Assert.Equal(HttpStatusCode.Unauthorized, guess.StatusCode);
        }

        var response = await PostLoginAsync(user.Email, ApiFactory.Password);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(60), response.Headers.RetryAfter?.Delta);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Ct);
        Assert.Equal("rate_limited", problem!.Extensions["code"]?.ToString());

        // Someone else signs in as usual, from the same address.
        var (_, other) = await api.SeedUserAsync();
        Assert.Equal(
            HttpStatusCode.OK,
            (await PostLoginAsync(other.Email, ApiFactory.Password)).StatusCode
        );
    }

    [Fact]
    public async Task Without_the_demo_there_are_no_demo_buttons_and_no_demo_login()
    {
        // The accounts of appsettings.Development.json are configured and the user exists: only
        // Demo:Enabled (false in ApiFactory) stands in the way.
        var (tenant, _) = await api.SeedUserAsync();
        await api.SeedAsync(
            User.Create(
                tenant.Id,
                "admin@northwind.demo",
                "not-a-real-hash",
                "Nadia",
                UserRole.TenantAdmin,
                DateTimeOffset.UtcNow
            )
        );

        var demo = await _client.GetFromJsonAsync<DemoAccountsResponse>(
            "/api/v1/auth/demo-accounts",
            Ct
        );
        var login = await _client.PostAsJsonAsync(
            "/api/v1/auth/demo-login",
            new DemoLoginRequest("northwind"),
            Ct
        );

        Assert.Empty(demo!.Accounts);
        Assert.Empty(demo.MissingKeys);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }

    [Fact]
    public async Task Health_endpoints_do_not_need_a_token()
    {
        var response = await _client.GetAsync("/health/ready", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private Task<HttpResponseMessage> PostLoginAsync(string email, string password)
    {
        return _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password), Ct);
    }

    private async Task<string> LoginAsync(string email)
    {
        var response = await _client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(email, ApiFactory.Password),
            Ct
        );
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<LoginResponse>(Ct))!.AccessToken;
    }
}
