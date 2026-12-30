using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TenantRag.Application.Agents;
using TenantRag.Domain.Common;

namespace TenantRag.Infrastructure.Agents;

/// <summary>
/// Short-lived tokens that the Worker makes for one step of one run (05 §5). An agent never gets the
/// user's own token: that lives longer and allows everything the user may do.
/// </summary>
public sealed class RunTokens(IOptions<RunTokenOptions> options, TimeProvider timeProvider)
{
    public const string Issuer = "tenantrag-worker";
    public const string Audience = "tenantrag-mcp";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly JsonWebTokenHandler _handler = new();

    public string Issue(RunIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var tools = ToolRights.For(identity.Agent, identity.Role);
        if (tools.Count == 0)
            throw new DomainException(
                $"A {identity.Role} may not use the tools of {identity.Agent}."
            );

        var now = timeProvider.GetUtcNow().UtcDateTime;
        return _handler.CreateToken(
            new SecurityTokenDescriptor
            {
                Issuer = Issuer,
                Audience = Audience,
                IssuedAt = now,
                NotBefore = now,
                Expires = now + Lifetime,
                Subject = new ClaimsIdentity([
                    new Claim(RunClaimTypes.UserId, identity.UserId.ToString()),
                    new Claim(RunClaimTypes.Role, identity.Role.ToString()),
                    new Claim(RunClaimTypes.TenantId, identity.TenantId.ToString()),
                    new Claim(RunClaimTypes.RunId, identity.RunId.ToString()),
                    new Claim(RunClaimTypes.DealId, identity.DealId.ToString()),
                    new Claim(RunClaimTypes.Agent, identity.Agent),
                    .. tools.Select(tool => new Claim(RunClaimTypes.Tools, tool)),
                ]),
                SigningCredentials = new SigningCredentials(
                    SigningKey(options.Value),
                    SecurityAlgorithms.HmacSha256
                ),
            }
        );
    }

    /// <summary>How the MCP server checks a token. Next to Issue, so the two cannot drift apart.</summary>
    public static TokenValidationParameters ValidationParameters(RunTokenOptions options) =>
        new()
        {
            ValidIssuer = Issuer,
            ValidAudience = Audience,
            IssuerSigningKey = SigningKey(options),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            NameClaimType = RunClaimTypes.UserId,
            RoleClaimType = RunClaimTypes.Role,
            ClockSkew = TimeSpan.FromSeconds(30),
        };

    private static SymmetricSecurityKey SigningKey(RunTokenOptions options) =>
        new(Encoding.UTF8.GetBytes(options.SigningKey));
}
