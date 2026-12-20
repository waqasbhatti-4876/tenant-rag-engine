using System.ComponentModel.DataAnnotations;

namespace TenantRag.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; init; } = null!;

    [Required]
    public string Audience { get; init; } = null!;

    /// <summary>At least 32 characters (256 bits) for HMAC-SHA256. Secret: user-secrets locally, SSM on the server.</summary>
    [Required, MinLength(32)]
    public string SigningKey { get; init; } = null!;

    [Range(1, 1440)]
    public int LifetimeMinutes { get; init; } = 60;
}
