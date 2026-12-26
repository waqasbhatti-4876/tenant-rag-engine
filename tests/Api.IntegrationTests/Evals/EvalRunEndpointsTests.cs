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

    [Fact]
    public async Task An_admin_scores_an_answer_by_hand_and_the_run_shows_the_agreement()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);
        var runId = await SeedJudgedRunAsync(tenant.Id);

        var scored = await client.PutAsJsonAsync(
            $"{Runs}/{runId}/results/t-001/hand-score",
            new { faithfulness = 4, relevance = 5 },
            Ct
        );

        Assert.Equal(HttpStatusCode.NoContent, scored.StatusCode);
        var result = (
            (
                await client.GetFromJsonAsync<List<EvalResultView>>(
                    $"{Runs}/{runId}/results",
                    Json,
                    Ct
                )
            )!
        ).Single(r => r.Key == "t-001");
        Assert.Equal(
            (5, 3, 4, 5),
            (result.Faithfulness, result.Relevance, result.HumanFaithfulness, result.HumanRelevance)
        );
        var run = Assert.Single(
            (await client.GetFromJsonAsync<List<EvalRunView>>(Runs, Json, Ct))!
        );
        Assert.Equal(new EvalCalibration(1, 1.0, 0.0), run.Calibration); // 5 vs 4 agrees, 3 vs 5 not
    }

    [Theory]
    [InlineData("t-001", 0, 3, HttpStatusCode.BadRequest, "invalid_score")]
    [InlineData("t-001", 3, 6, HttpStatusCode.BadRequest, "invalid_score")]
    [InlineData("t-002", 3, 3, HttpStatusCode.BadRequest, "no_answer")]
    [InlineData("t-999", 3, 3, HttpStatusCode.NotFound, null)]
    public async Task A_score_by_hand_needs_1_to_5_and_an_answer(
        string key,
        int faithfulness,
        int relevance,
        HttpStatusCode status,
        string? code
    )
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);
        var runId = await SeedJudgedRunAsync(tenant.Id);

        var response = await client.PutAsJsonAsync(
            $"{Runs}/{runId}/results/{key}/hand-score",
            new { faithfulness, relevance },
            Ct
        );

        Assert.Equal(status, response.StatusCode);
        if (code is not null)
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<Problem>(Ct))?.Code);
    }

    [Fact]
    public async Task Users_who_are_not_admins_cannot_score_and_other_tenants_get_404()
    {
        var (tenant, _) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var (_, stranger) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var runId = await SeedJudgedRunAsync(tenant.Id);
        var url = $"{Runs}/{runId}/results/t-001/hand-score";
        var score = new { faithfulness = 4, relevance = 4 };

        var asUser = await (await api.CreateClientForAsync(user.Email)).PutAsJsonAsync(
            url,
            score,
            Ct
        );
        var asStranger = await (await api.CreateClientForAsync(stranger.Email)).PutAsJsonAsync(
            url,
            score,
            Ct
        );

        Assert.Equal(HttpStatusCode.Forbidden, asUser.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, asStranger.StatusCode);
    }

    /// <summary>A finished run with one judged answer (5 and 3) and one question that failed.</summary>
    private async Task<Guid> SeedJudgedRunAsync(Guid tenantId)
    {
        var now = DateTimeOffset.UtcNow;
        var run = EvalRun.Queue(tenantId, EvalReranker.None, "answer.v1", "judge.v1", now);
        var answered = Unanswerable(tenantId, "t-001");
        var failed = Unanswerable(tenantId, "t-002");
        var judged = new EvalOutcome(
            "Lookup",
            "I couldn't find this in your documents.",
            [],
            [],
            null,
            null,
            [],
            0.001m,
            900,
            null,
            new JudgeVerdict(5, 3, [], "The sources lack it.")
        );
        var error = new EvalOutcome(null, null, [], [], null, null, [], 0m, 10, "Down.", null);
        await api.SeedAsync(
            run,
            answered,
            failed,
            EvalResult.Record(run.Id, answered, judged, now),
            EvalResult.Record(run.Id, failed, error, now)
        );
        return run.Id;
    }

    private static GoldenQuestion Unanswerable(Guid tenantId, string key) =>
        GoldenQuestion.Create(
            tenantId,
            key,
            new GoldenEntry(
                $"Question {key}?",
                GoldenCategory.Unanswerable,
                "I couldn't find this in your documents.",
                null,
                [],
                [],
                []
            )
        );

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
