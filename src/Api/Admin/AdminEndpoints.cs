using Microsoft.AspNetCore.Http.HttpResults;
using TenantRag.Api.Auth;
using TenantRag.Application.Usage;

namespace TenantRag.Api.Admin;

/// <summary>The tenant admin's pages (05 §7): what the tenant's AI calls cost.</summary>
public static class AdminEndpoints
{
    /// <summary>Without dates, the report covers the last 30 days, today included.</summary>
    public const int DefaultDays = 30;

    /// <summary>The longest report: a year (a leap year has 366 days).</summary>
    public const int MaxDays = 366;

    public static IEndpointRouteBuilder MapAdminEndpoints(this IEndpointRouteBuilder routes)
    {
        var group = routes
            .MapGroup("/admin")
            .WithTags("Admin")
            .RequireAuthorization(Policies.TenantAdmin);

        group.MapGet("/usage", GetUsageAsync).ProducesProblem(StatusCodes.Status400BadRequest);

        return routes;
    }

    /// <param name="from">First day (UTC), e.g. 2026-12-01. Default: 29 days before <paramref name="to"/>.</param>
    /// <param name="to">Last day (UTC), included. Default: today.</param>
    private static async Task<Results<Ok<UsageReport>, ProblemHttpResult>> GetUsageAsync(
        IUsageReports reports,
        TimeProvider timeProvider,
        CancellationToken cancellationToken,
        DateOnly? from = null,
        DateOnly? to = null
    )
    {
        var lastDay = to ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        var firstDay = from ?? lastDay.AddDays(-(DefaultDays - 1));
        var days = lastDay.DayNumber - firstDay.DayNumber + 1;
        if (days < 1 || days > MaxDays)
        {
            return TypedResults.Problem(
                title: "Invalid range",
                statusCode: StatusCodes.Status400BadRequest,
                detail: $"'from' must be on or before 'to', and a report covers at most {MaxDays} days.",
                extensions: new Dictionary<string, object?> { ["code"] = "invalid_range" }
            );
        }

        var report = await reports.GetAsync(firstDay, lastDay, cancellationToken);
        return TypedResults.Ok(report);
    }
}
