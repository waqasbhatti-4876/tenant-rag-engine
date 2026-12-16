using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using TenantRag.Application.Auth;

namespace TenantRag.Api.Auth;

public sealed class TokenIssuer(IOptions<JwtOptions> options, TimeProvider timeProvider)
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, int ExpiresInSeconds) Issue(AuthenticatedUser user)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var lifetime = TimeSpan.FromMinutes(_options.LifetimeMinutes);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now + lifetime,
            Subject = new ClaimsIdentity([
                new Claim(TenantClaimTypes.UserId, user.Id.ToString()),
                new Claim(TenantClaimTypes.TenantId, user.TenantId.ToString()),
                new Claim(TenantClaimTypes.Role, user.Role),
                new Claim(TenantClaimTypes.Email, user.Email),
                new Claim(TenantClaimTypes.Name, user.DisplayName),
            ]),
            SigningCredentials = new SigningCredentials(
                CreateSigningKey(_options),
                SecurityAlgorithms.HmacSha256
            ),
        };

        return (_handler.CreateToken(descriptor), (int)lifetime.TotalSeconds);
    }

    public static SymmetricSecurityKey CreateSigningKey(JwtOptions options) =>
        new(Encoding.UTF8.GetBytes(options.SigningKey));
}
