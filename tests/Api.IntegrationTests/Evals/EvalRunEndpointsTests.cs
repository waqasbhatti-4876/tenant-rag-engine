using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TenantRag.Api.Evals;
using TenantRag.Application.Evals;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Evals;

/// <summary>POST and GET /admin/evals/runs: eval runs over the golden set (07 §5). Nothing runs: no AI is paid.</summary>
public sealed class EvalRunEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Runs = "/api/v1/admin/evals/runs";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_admin_starts_a_run_it_is_queued_and_listed()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);
        await ImportOneQuestionAsync(client);

        var response = await client.PostAsync(Runs, null, Ct); // no body: the chat's reranker

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var runId = (await response.Content.ReadFromJsonAsync<StartRunResponse>(Ct))!.RunId;
        Assert.Equal(
            $"/api/v1/admin/evals/runs/{runId}/results",
            response.Headers.Location?.OriginalString
        );
        Assert.Contains((tenant.Id, runId), api.EvalQueue.Runs);

        var run = Assert.Single(
            (await client.GetFromJsonAsync<List<EvalRunView>>(Runs, Json, Ct))!
        );
        Assert.Equal(
            (runId, EvalRunStatus.Queued, EvalReranker.CrossEncoder),
            (run.Id, run.Status, run.Reranker)
        );
        Assert.Empty(
            (
                await client.GetFromJsonAsync<List<EvalResultView>>(
                    $"{Runs}/{runId}/results",
                    Json,
                    Ct
                )
            )!
        );
    }

    [Fact]
    public async Task A_run_without_the_reranker_and_one_run_at_a_time()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);
        await ImportOneQuestionAsync(client);

        var first = await client.PostAsJsonAsync(Runs, new { reranker = "None" }, Ct);
        var second = await client.PostAsync(Runs, null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        Assert.Equal(
            EvalReranker.None,
            Assert
                .Single((await client.GetFromJsonAsync<List<EvalRunView>>(Runs, Json, Ct))!)
                .Reranker
        );
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal(
            "run_in_progress",
            (await second.Content.ReadFromJsonAsync<Problem>(Ct))?.Code
        );
    }

    [Fact]
    public async Task Without_golden_questions_there_is_nothing_to_run()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.PostAsync(Runs, null, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            "no_golden_questions",
            (await response.Content.ReadFromJsonAsync<Problem>(Ct))?.Code
        );
    }

    [Fact]
    public async Task Results_of_an_unknown_run_are_404_and_users_who_are_not_admins_get_403()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var adminClient = await api.CreateClientForAsync(admin.Email);
        var userClient = await api.CreateClientForAsync(user.Email);

        var unknown = await adminClient.GetAsync($"{Runs}/{Guid.CreateVersion7()}/results", Ct);

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await userClient.GetAsync(Runs, Ct)).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await userClient.PostAsync(Runs, null, Ct)).StatusCode
        );
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await userClient.GetAsync($"{Runs}/{Guid.CreateVersion7()}/results", Ct)).StatusCode
        );
    }

    /// <summary>An unanswerable question needs no document.</summary>
    private static async Task ImportOneQuestionAsync(HttpClient client)
    {
        var response = await client.PutAsync(
            "/api/v1/admin/evals/golden-questions",
            new StringContent(
                """
                { "questions": [ { "key": "t-001", "question": "What was Prologis's occupancy rate?",
                  "category": "unanswerable", "expectedAnswer": "I couldn't find this in your documents." } ] }
                """,
                System.Text.Encoding.UTF8,
                "application/json"
            ),
            Ct
        );
        response.EnsureSuccessStatusCode();
    }

    private sealed record Problem(string? Code);
}
