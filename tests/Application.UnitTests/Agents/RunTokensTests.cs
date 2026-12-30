using System.Security.Claims;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TenantRag.Application.Agents;
using TenantRag.Domain.Common;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Agents;

namespace TenantRag.Application.UnitTests.Agents;

public class RunTokensTests
{
    private const string Key = "run-token-test-key-0123456789abcdef";

    private static readonly RunIdentity Identity = new(
        TenantId: Guid.CreateVersion7(),
        RunId: Guid.CreateVersion7(),
        DealId: Guid.CreateVersion7(),
        UserId: Guid.CreateVersion7(),
        UserRole.TenantUser,
        AgentNames.Compliance
    );

    private static string Issue(
        RunIdentity? identity = null,
        string key = Key,
        TimeSpan age = default
    ) =>
        new RunTokens(
            Options.Create(new RunTokenOptions { SigningKey = key }),
            new ShiftedClock(-age)
        ).Issue(identity ?? Identity);

    /// <summary>As the MCP server does it.</summary>
    private static Task<TokenValidationResult> ValidateAsync(string token) =>
        new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(
            token,
            RunTokens.ValidationParameters(new RunTokenOptions { SigningKey = Key })
        );

    [Fact]
    public async Task The_server_reads_back_who_and_what_the_token_was_made_for()
    {
        var result = await ValidateAsync(Issue());

        Assert.True(result.IsValid, result.Exception?.Message);
        var principal = new ClaimsPrincipal(result.ClaimsIdentity);
        Assert.Equal(Identity, RunIdentity.From(principal));
        Assert.Equal(
            [ToolNames.GetDeal, ToolNames.SearchDealDocuments],
            principal.FindAll(RunClaimTypes.Tools).Select(c => c.Value)
        );
    }

    [Fact]
    public async Task A_token_with_one_tool_names_that_tool()
    {
        var reviewer = Identity with
        {
            Role = UserRole.TenantReviewer,
            Agent = AgentNames.Executor,
        };

        var result = await ValidateAsync(Issue(reviewer));

        var tool = Assert.Single(result.ClaimsIdentity.FindAll(RunClaimTypes.Tools));
        Assert.Equal(ToolNames.ExecuteDecision, tool.Value);
    }

    [Fact]
    public void There_is_no_token_without_tools()
    {
        var analyst = Identity with { Agent = AgentNames.Executor };

        Assert.Throws<DomainException>(() => Issue(analyst));
    }

    [Fact]
    public async Task A_token_lives_five_minutes()
    {
        // The server allows 30 seconds of difference between two clocks.
        Assert.True((await ValidateAsync(Issue(age: TimeSpan.FromMinutes(5)))).IsValid);

        var old = await ValidateAsync(Issue(age: TimeSpan.FromMinutes(6)));
        Assert.IsType<SecurityTokenExpiredException>(old.Exception);
    }

    [Fact]
    public async Task A_token_signed_with_another_key_is_refused()
    {
        var result = await ValidateAsync(Issue(key: "another-key-of-more-than-32-characters"));

        Assert.False(result.IsValid);
    }

    [Theory]
    [InlineData("tenantrag-api", RunTokens.Audience)]
    [InlineData(RunTokens.Issuer, "tenantrag-web")]
    public async Task A_token_for_something_else_is_refused(string issuer, string audience)
    {
        // Even with the right key, e.g. when someone sets both keys to the same value.
        var token = new JsonWebTokenHandler().CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                Expires = DateTime.UtcNow.AddMinutes(5),
                SigningCredentials = new SigningCredentials(
                    new SymmetricSecurityKey(System.Text.Encoding.UTF8.GetBytes(Key)),
                    SecurityAlgorithms.HmacSha256
                ),
            }
        );

        Assert.False((await ValidateAsync(token)).IsValid);
    }

    [Theory]
    [InlineData(RunClaimTypes.TenantId, null)]
    [InlineData(RunClaimTypes.TenantId, "acme")]
    [InlineData(RunClaimTypes.TenantId, "00000000-0000-0000-0000-000000000000")]
    [InlineData(RunClaimTypes.RunId, null)]
    [InlineData(RunClaimTypes.DealId, null)]
    [InlineData(RunClaimTypes.UserId, null)]
    [InlineData(RunClaimTypes.Role, null)]
    [InlineData(RunClaimTypes.Role, "Boss")]
    [InlineData(RunClaimTypes.Role, "99")]
    [InlineData(RunClaimTypes.Agent, null)]
    [InlineData(RunClaimTypes.Agent, "")]
    public void An_incomplete_identity_is_no_identity(string type, string? value)
    {
        var claims = new Dictionary<string, string?>
        {
            [RunClaimTypes.TenantId] = Identity.TenantId.ToString(),
            [RunClaimTypes.RunId] = Identity.RunId.ToString(),
            [RunClaimTypes.DealId] = Identity.DealId.ToString(),
            [RunClaimTypes.UserId] = Identity.UserId.ToString(),
            [RunClaimTypes.Role] = nameof(UserRole.TenantUser),
            [RunClaimTypes.Agent] = AgentNames.Compliance,
        };
        Assert.Equal(Identity, RunIdentity.From(Principal(claims))); // complete, so it works

        claims[type] = value;

        Assert.Null(RunIdentity.From(Principal(claims)));
    }

    private static ClaimsPrincipal Principal(Dictionary<string, string?> claims) =>
        new(
            new ClaimsIdentity(
                claims.Where(c => c.Value is not null).Select(c => new Claim(c.Key, c.Value!)),
                "test"
            )
        );

    private sealed class ShiftedClock(TimeSpan shift) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => base.GetUtcNow() + shift;
    }
}
