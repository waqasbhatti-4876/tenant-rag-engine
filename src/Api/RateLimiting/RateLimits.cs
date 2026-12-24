using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;

namespace TenantRag.Api.RateLimiting;

/// <summary>
/// Sliding one-minute windows, in memory: there is one Api process (09). Hub calls do not pass through
/// ASP.NET Core's rate limiting middleware (only the connection does), so the hub asks here itself.
/// </summary>
public sealed class RateLimits : IDisposable
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>
    /// For the Retry-After header. A sliding window does not say when its next permit comes back,
    /// only that it is within one window, so this is an upper bound.
    /// </summary>
    public static readonly int RetryAfterSeconds = (int)Window.TotalSeconds;

    private readonly PartitionedRateLimiter<string> _logins;
    private readonly PartitionedRateLimiter<Question> _questions;

    public RateLimits(IOptions<RateLimitOptions> options)
    {
        var limits = options.Value;
        _logins = PartitionedRateLimiter.Create<string, string>(key =>
            RateLimitPartition.GetSlidingWindowLimiter(key, _ => PerMinute(limits.LoginsPerMinute))
        );

        // The user's limit first: when it refuses, the tenant's is not asked, so one user sending
        // too many questions does not use up the questions of the others.
        _questions = PartitionedRateLimiter.CreateChained(
            PartitionedRateLimiter.Create<Question, Guid>(q =>
                RateLimitPartition.GetSlidingWindowLimiter(q.UserId, _ =>
                    PerMinute(limits.QuestionsPerUserPerMinute)
                )
            ),
            PartitionedRateLimiter.Create<Question, Guid>(q =>
                RateLimitPartition.GetSlidingWindowLimiter(q.TenantId, _ =>
                    PerMinute(limits.QuestionsPerTenantPerMinute)
                )
            )
        );
    }

    /// <summary>One login attempt, successful or not, counted per email and IP address (08 T6).</summary>
    public bool TryLogin(string? ipAddress, string email) =>
        TryAcquire(_logins, $"{ipAddress}|{email.Trim().ToLowerInvariant()}");

    /// <summary>
    /// One demo login, counted per IP address: it needs no password, so the address is all there
    /// is to count. Shares the login limit's number, in its own partitions.
    /// </summary>
    public bool TryDemoLogin(string? ipAddress) => TryAcquire(_logins, $"demo|{ipAddress}");

    /// <summary>One question, counted for the user and for the tenant (07 §7).</summary>
    public bool TryAsk(Guid tenantId, Guid userId) =>
        TryAcquire(_questions, new Question(tenantId, userId));

    public void Dispose()
    {
        _logins.Dispose();
        _questions.Dispose();
    }

    private static bool TryAcquire<T>(PartitionedRateLimiter<T> limiter, T resource)
    {
        // A window's permit is used when it is taken: disposing the lease does not give it back.
        using var lease = limiter.AttemptAcquire(resource);
        return lease.IsAcquired;
    }

    /// <summary>Six 10-second segments: a permit comes back one minute after it was used.</summary>
    private static SlidingWindowRateLimiterOptions PerMinute(int permits)
    {
        return new()
        {
            PermitLimit = permits,
            Window = Window,
            SegmentsPerWindow = 6,
            QueueLimit = 0,
        };
    }

    private readonly record struct Question(Guid TenantId, Guid UserId);
}
