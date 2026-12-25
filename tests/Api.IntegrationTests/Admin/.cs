using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TenantRag.Application.Budgets;
using TenantRag.Application.Usage;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Admin;

/// <summary>GET /admin/usage: what the tenant's AI calls cost (05 §7).</summary>
public sealed class AdminUsageTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_admin_sees_the_last_30_days_of_their_tenant()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var (other, _) = await api.SeedUserAsync(UserRole.TenantAdmin);
        await api.SeedAsync(
            Call(tenant.Id, 0.25m, Today.AddDays(-29)), // the first of the 30 days
            Call(tenant.Id, 0.50m, Today),
            Call(tenant.Id, 4.00m, Today.AddDays(-30)), // one day too early
            Call(other.Id, 8.00m, Today) // another tenant
        );
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.GetAsync("/api/v1/admin/usage", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var report = await response.Content.ReadFromJsonAsync<UsageReport>(Json, Ct);
        Assert.Equal((Today.AddDays(-29), Today), (report!.From, report.To));
        Assert.Equal(0.75m, report.Totals.CostUsd);
        Assert.Equal(
            [
                new DailyCost(Today.AddDays(-29), LlmPurpose.Answer, 0.25m),
                new DailyCost(Today, LlmPurpose.Answer, 0.50m),
            ],
            report.Days
        );
        Assert.Equal(10m, report.Budget.BudgetUsd); // ApiFactory's tenants have $10 a month
    }

    [Fact]
    public async Task The_days_can_be_chosen()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.PlatformAdmin);
        await api.SeedAsync(
            Call(tenant.Id, 0.25m, Today.AddDays(-3)),
            Call(tenant.Id, 0.50m, Today.AddDays(-2)),
            Call(tenant.Id, 1.00m, Today)
        );
        var client = await api.CreateClientForAsync(admin.Email);
        var (from, to) = (Today.AddDays(-3), Today.AddDays(-2));

        var report = await client.GetFromJsonAsync<UsageReport>(
            $"/api/v1/admin/usage?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}",
            Json,
            Ct
        );

        Assert.Equal((from, to, 0.75m), (report!.From, report.To, report.Totals.CostUsd));
    }

    [Fact]
    public async Task Warns_from_80_percent_of_the_monthly_budget()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        await api.SeedAsync(Call(tenant.Id, 8.00m, Today)); // $8 of $10
        var client = await api.CreateClientForAsync(admin.Email);

        var report = await client.GetFromJsonAsync<UsageReport>("/api/v1/admin/usage", Json, Ct);

        Assert.Equal(new UsageBudget(8m, 10m, 0.8m, BudgetLevel.Warning), report!.Budget);
    }

    [Theory]
    [InlineData("from=2026-12-02&to=2026-12-01")] // from after to
    [InlineData("from=2025-01-01&to=2026-01-02")] // 367 days: one more than a leap year
    public async Task A_wrong_range_returns_400(string query)
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.GetAsync($"/api/v1/admin/usage?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Problem>(Ct);
        Assert.Equal("invalid_range", problem?.Code);
    }

    [Fact]
    public async Task A_year_is_allowed()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.GetAsync(
            "/api/v1/admin/usage?from=2024-01-01&to=2024-12-31",
            Ct
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // 2024 is a leap year: 366 days
    }

    [Fact]
    public async Task A_user_who_is_not_an_admin_gets_403()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.GetAsync("/api/v1/admin/usage", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Without_a_token_returns_401()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/api/v1/admin/usage", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>An answer at noon (UTC) of this day, so the test does not depend on the time it runs.</summary>
    private static LlmCall Call(Guid tenantId, decimal costUsd, DateOnly day) =>
        LlmCall.Create(
            tenantId,
            LlmPurpose.Answer,
            "claude-sonnet-5-5",
            900,
            60,
            costUsd,
            1500,
            new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)
        );

    private sealed record Problem(string? Code);
}
