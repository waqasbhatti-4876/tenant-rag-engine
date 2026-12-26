using TenantRag.Api.Security;

namespace TenantRag.Api.IntegrationTests.Security;

/// <summary>Every Api response carries the security headers (08 §4), refusals and errors too.</summary>
public sealed class SecurityHeadersTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("/health/live")] // 200
    [InlineData("/api/v1/documents")] // 401: no token
    [InlineData("/api/v1/no-such-endpoint")] // 404
    public async Task Each_response_has_the_security_headers(string path)
    {
        using var client = api.CreateClient();

        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);

        Assert.Equal(
            SecurityHeaders.ContentSecurityPolicy,
            Header(response, "Content-Security-Policy")
        );
        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
    }

    private static string? Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : null;
}
