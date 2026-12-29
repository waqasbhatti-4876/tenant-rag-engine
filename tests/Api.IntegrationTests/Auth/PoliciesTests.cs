using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Api.Auth;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Auth;

/// <summary>Which role may do what, as registered in Program.cs.</summary>
public sealed class PoliciesTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData(Policies.Reviewer, UserRole.TenantUser, false)]
    [InlineData(Policies.Reviewer, UserRole.TenantReviewer, true)]
    [InlineData(Policies.Reviewer, UserRole.TenantAdmin, true)]
    [InlineData(Policies.Reviewer, UserRole.PlatformAdmin, true)]
    [InlineData(Policies.TenantAdmin, UserRole.TenantUser, false)]
    [InlineData(Policies.TenantAdmin, UserRole.TenantReviewer, false)]
    [InlineData(Policies.TenantAdmin, UserRole.TenantAdmin, true)]
    [InlineData(Policies.TenantAdmin, UserRole.PlatformAdmin, true)]
    public async Task A_policy_lets_in_only_its_roles(string policy, UserRole role, bool allowed)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();
        var user = new ClaimsPrincipal(
            new ClaimsIdentity([new Claim(ClaimTypes.Role, role.ToString())], "test")
        );

        var result = await authorization.AuthorizeAsync(user, policy);

        Assert.Equal(allowed, result.Succeeded);
    }
}
