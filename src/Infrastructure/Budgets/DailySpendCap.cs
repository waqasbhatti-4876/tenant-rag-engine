using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TenantRag.Application.Budgets;
using TenantRag.Application.Keys;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.Budgets;

/// <summary>
/// Today's llm_calls of every tenant against the cap. RLS shows the app only its own tenant's rows, so
/// the sum comes from app_spend_since, which runs as the table owner and returns nothing but the total.
/// Calls paid with a tenant's own key are left out: the cap protects whoever runs the app.
/// </summary>
public sealed class DailySpendCap(
    AppDbContext db,
    IAiKeys keys,
    TimeProvider timeProvider,
    IOptions<SpendCapOptions> options
) : ISpendCap
{
    public async Task<bool> IsReachedAsync(CancellationToken cancellationToken)
    {
        if (options.Value.DailySpendCapUsd is not { } cap)
            return false;

        if (await keys.PaysForItselfAsync(cancellationToken))
            return false;
        var dayStart = new DateTimeOffset(timeProvider.GetUtcNow().UtcDateTime.Date, TimeSpan.Zero);
        var spent = await db
            .Database.SqlQuery<decimal>($"SELECT app_spend_since({dayStart}) AS \"Value\"")
            .SingleAsync(cancellationToken);
        return spent >= cap;
    }
}
