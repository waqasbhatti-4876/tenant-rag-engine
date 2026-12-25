using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TenantRag.Application.Budgets;
using TenantRag.Application.Usage;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Budgets;
using TenantRag.Infrastructure.FinOps;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Llm;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.FinOps;

public sealed class UsageReportsTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private const string Haiku = "claude-haiku-5-5";
    private const string Sonnet = "claude-sonnet-5-5";
    private const string Embedding = "text-embedding-3-small"; // not in the Claude price table

    private static readonly DateOnly From = new(2026, 3, 10);
    private static readonly DateOnly To = new(2026, 3, 11);
    private static readonly DateTimeOffset Now = new(2026, 3, 31, 12, 0, 0, TimeSpan.Zero);

    private static readonly PricingOptions Prices = new()
    {
        Models =
        {
            [Sonnet] = new ModelPrice
            {
                Input = 2.00m,
                Output = 10.00m,
                CacheWrite = 2.50m,
                CacheRead = 0.10m,
            },
        },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Adds_up_the_tenants_calls_of_the_days_by_day_purpose_and_model()
    {
        var acme = await SeedAcmeAsync(budget: 3.50m);
        var globex = NewTenant("Globex", 10m);
        await SeedAsync(
            globex,
            Call(globex, LlmPurpose.Answer, Sonnet, 4.00m, At(2026, 3, 10, 9, 0, 0)) // another tenant
        );

        var report = await GetAsAsync(acme.Id);

        Assert.Equal((From, To), (report.From, report.To));
        Assert.Equal(
            [
                new DailyCost(From, LlmPurpose.Route, 0.001m),
                new DailyCost(From, LlmPurpose.Answer, 0.004m),
                new DailyCost(To, LlmPurpose.Route, 0.002m),
                new DailyCost(To, LlmPurpose.Answer, 0.010m),
                new DailyCost(To, LlmPurpose.EmbedIngest, 0.0001m),
            ],
            report.Days
        );
        Assert.Equal(
            [
                new PurposeUsage(LlmPurpose.Answer, 2, 1800, 120, 0.014m),
                new PurposeUsage(LlmPurpose.Route, 2, 1800, 120, 0.003m),
                new PurposeUsage(LlmPurpose.EmbedIngest, 1, 900, 60, 0.0001m),
            ],
            report.Purposes
        );
        // 1,000 tokens read from the cache saved (2.00 - 0.10) / 1M each; 200 written cost 0.50 / 1M more.
        Assert.Equal(
            [
                new ModelUsage(Sonnet, 2, 1800, 120, 1000, 200, 0.014m, 0.0018m),
                new ModelUsage(Haiku, 2, 1800, 120, 0, 0, 0.003m, 0m),
                new ModelUsage(Embedding, 1, 900, 60, 0, 0, 0.0001m, 0m),
            ],
            report.Models
        );
    }

    [Fact]
    public async Task Counts_each_answered_question_once_with_everything_it_cost()
    {
        var acme = await SeedAcmeAsync(budget: 3.50m);

        var totals = (await GetAsAsync(acme.Id)).Totals;

        // First answer 0.001 + 0.004, second 0.002 + 0.010; the ingestion call is no question.
        Assert.Equal(5, totals.Calls);
        Assert.Equal(0.0171m, totals.CostUsd);
        Assert.Equal(0.0018m, totals.CacheSavingsUsd);
        // 1,000 read of 4 × 900 + 1,000 + 200 prompt tokens; the embedding's 900 do not count.
        Assert.Equal(0.2083m, totals.CacheHitShare);
        Assert.Equal(2, totals.Questions);
        Assert.Equal(0.0085m, totals.AverageQuestionCostUsd);
        Assert.Equal(0.012m, totals.P95QuestionCostUsd);
    }

    [Fact]
    public async Task The_budget_is_this_months_whatever_the_days()
    {
        // March so far: the 0.0171 of the report's days, plus 1.00 and 2.00 on other days.
        var acme = await SeedAcmeAsync(budget: 3.50m);

        var budget = (await GetAsAsync(acme.Id)).Budget;

        Assert.Equal(new UsageBudget(3.0171m, 3.50m, 0.862m, BudgetLevel.Warning), budget);
    }

    [Fact]
    public async Task A_tenant_without_calls_gets_zeros()
    {
        var tenant = NewTenant("Initech", 10m);
        await SeedAsync(tenant);

        var report = await GetAsAsync(tenant.Id);

        Assert.Empty(report.Days);
        Assert.Empty(report.Purposes);
        Assert.Empty(report.Models);
        Assert.Equal(new UsageTotals(0, 0m, 0m, 0m, 0, 0m, 0m), report.Totals);
        Assert.Equal(new UsageBudget(0m, 10m, 0m, BudgetLevel.Ok), report.Budget);
    }

    /// <summary>
    /// Acme's two answered questions on the report's days, an ingestion call, and a call just before
    /// and just after the days.
    /// </summary>
    private async Task<Tenant> SeedAcmeAsync(decimal budget)
    {
        var acme = NewTenant("Acme", budget);
        var alice = User.Create(
            acme.Id,
            $"alice-{Guid.CreateVersion7():N}@acme.test",
            "hash",
            "Alice",
            UserRole.TenantUser,
            Now
        );
        var chat = ChatSession.Start(Guid.CreateVersion7(), acme.Id, alice.Id, "Revenue?", Now);
        var first = Answer(acme, chat);
        var second = Answer(acme, chat);

        await SeedAsync(
            acme,
            alice,
            chat,
            first,
            second,
            Call(acme, LlmPurpose.Route, Haiku, 0.001m, At(2026, 3, 10, 0, 0, 0), first), // first moment of the days
            Call(
                acme,
                LlmPurpose.Answer,
                Sonnet,
                0.004m,
                At(2026, 3, 10, 0, 0, 2),
                first,
                cacheRead: 1000,
                cacheWrite: 200
            ),
            Call(acme, LlmPurpose.Route, Haiku, 0.002m, At(2026, 3, 11, 23, 59, 50), second),
            Call(acme, LlmPurpose.Answer, Sonnet, 0.010m, At(2026, 3, 11, 23, 59, 59), second), // last second
            Call(acme, LlmPurpose.EmbedIngest, Embedding, 0.0001m, At(2026, 3, 11, 8, 0, 0)),
            Call(acme, LlmPurpose.Answer, Sonnet, 1.00m, At(2026, 3, 9, 23, 59, 59)), // the day before
            Call(acme, LlmPurpose.Answer, Sonnet, 2.00m, At(2026, 3, 12, 0, 0, 0)) // the day after
        );
        return acme;
    }

    private async Task<UsageReport> GetAsAsync(Guid tenantId)
    {
        await using var scope = db.CreateScope(tenantId);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var reports = new UsageReports(
            context,
            new TenantBudget(context, new FixedClock(Now)),
            Options.Create(Prices)
        );
        return await reports.GetAsync(From, To, Ct);
    }

    private async Task SeedAsync(params object[] entities)
    {
        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(entities);
        await migrator.SaveChangesAsync(Ct);
    }

    private static Tenant NewTenant(string name, decimal budget) =>
        Tenant.Create(name, $"{name.ToLowerInvariant()}-{Guid.CreateVersion7():N}", budget, Now);

    private static Message Answer(Tenant tenant, ChatSession chat) =>
        Message.FromAssistant(
            Guid.CreateVersion7(),
            tenant.Id,
            chat.Id,
            "Revenue was $5.2m [1].",
            "Lookup",
            "answer.v1",
            Now
        );

    private static LlmCall Call(
        Tenant tenant,
        LlmPurpose purpose,
        string model,
        decimal costUsd,
        DateTimeOffset at,
        Message? answer = null,
        int cacheRead = 0,
        int cacheWrite = 0
    ) =>
        LlmCall.Create(
            tenant.Id,
            purpose,
            model,
            900,
            60,
            costUsd,
            1500,
            at,
            answer?.Id,
            cacheRead,
            cacheWrite
        );

    private static DateTimeOffset At(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int second
    ) => new(year, month, day, hour, minute, second, TimeSpan.Zero);

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow()
        {
            return now;
        }
    }
}
