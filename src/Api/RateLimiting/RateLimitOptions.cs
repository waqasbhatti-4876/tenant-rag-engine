using System.ComponentModel.DataAnnotations;

namespace TenantRag.Api.RateLimiting;

/// <summary>Requests per minute (07 §7, 08 T6). Section "RateLimits" in appsettings.</summary>
public sealed class RateLimitOptions
{
    public const string SectionName = "RateLimits";

    /// <summary>Login attempts per minute for one email from one IP address.</summary>
    [Range(1, 1_000)]
    public int LoginsPerMinute { get; init; } = 5;

    [Range(1, 1_000)]
    public int QuestionsPerUserPerMinute { get; init; } = 10;

    [Range(1, 10_000)]
    public int QuestionsPerTenantPerMinute { get; init; } = 60;
}
