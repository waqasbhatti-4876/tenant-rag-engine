using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.SignalR.Client;
using TenantRag.Api.Realtime;
using TenantRag.Application.Questions;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;

namespace TenantRag.Api.IntegrationTests.Realtime;

/// <summary>
/// The demo kill switch (07 §7) through the hub: today's spending of all tenants against the cap, read
/// as app_user with the real function. Refused before any paid call, so no fakes are needed.
/// </summary>
public sealed class SpendCapTests(SpendCapApiFactory api) : IClassFixture<SpendCapApiFactory>
{
    [Fact]
    public async Task Once_all_tenants_together_reach_the_cap_the_demo_pauses()
    {
        var (_, user) = await api.SeedUserAsync(); // its own tenant has spent nothing
        var other = Tenant.Create(
            "Other",
            $"other-{Guid.CreateVersion7():N}",
            10m,
            DateTimeOffset.UtcNow
        );
        await api.SeedAsync(
            other,
            LlmCall.Create(
                other.Id,
                LlmPurpose.Answer,
                "sonnet",
                900,
                60,
                SpendCapApiFactory.CapUsd,
                1500,
                DateTimeOffset.UtcNow
            )
        );
        await using var hub = api.CreateHubConnection(await api.LoginAsync(user.Email));
        await hub.StartAsync(TestContext.Current.CancellationToken);

        var events = new List<Envelope>();
        await foreach (
            var item in hub.StreamAsync<Envelope>(
                "Ask",
                new AskRequest("What was revenue?", null, Guid.CreateVersion7()),
                TestContext.Current.CancellationToken
            )
        )
            events.Add(item);

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AskError.DemoPaused, error.Data.GetProperty("code").GetString());
    }

    private sealed record Envelope(string Type, Guid MessageId, int Seq, JsonElement Data);
}

/// <summary>The Api with the demo's daily cap set.</summary>
public sealed class SpendCapApiFactory : ApiFactory
{
    public const decimal CapUsd = 0.50m;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Demo:DailySpendCapUsd", "0.50");
    }
}
