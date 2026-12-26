using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TenantRag.Api.Evals;
using TenantRag.Api.IntegrationTests.Fakes;
using TenantRag.Application.Evals;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Llm;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Evals;

namespace TenantRag.Api.IntegrationTests.Evals;

/// <summary>
/// A whole run, end to end: the endpoint queues it, the Api's Hangfire server runs the job, the job asks
/// through the real pipeline and database. Claude and OpenAI are fakes, so nothing is paid.
/// </summary>
public sealed class EvalRunJobTests(EvalRunJobTests.Factory api)
    : IClassFixture<EvalRunJobTests.Factory>
{
    private const string Runs = "/api/v1/admin/evals/runs";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_queued_run_is_run_by_the_api_and_scored()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        await SeedReportAsync(admin);
        var client = await api.CreateClientForAsync(admin.Email);
        var import = await client.PutAsync(
            "/api/v1/admin/evals/golden-questions",
            new StringContent(
                """
                { "questions": [
                  { "key": "t-001", "question": "What was revenue?", "category": "lookup",
                    "expectedAnswer": "The answer.", "expectedDocument": "report.pdf",
                    "expectedPages": [4], "mustContain": ["answer"] } ] }
                """,
                System.Text.Encoding.UTF8,
                "application/json"
            ),
            Ct
        );
        import.EnsureSuccessStatusCode();

        // Without the reranker: the cross-encoder would call the parser service.
        var started = await client.PostAsJsonAsync(Runs, new { reranker = "None" }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, started.StatusCode);
        var runId = (await started.Content.ReadFromJsonAsync<StartRunResponse>(Ct))!.RunId;

        var run = await WaitUntilDoneAsync(client, runId);

        Assert.Equal(EvalRunStatus.Finished, run.Status);
        Assert.Equal((1, 1, 1.0, 1.0), (run.Questions, run.Passed, run.RecallAt5, run.Mrr));
        // Plan 0.002 + embedding 0.0001 + answer 0.002 + judge 0.002.
        Assert.Equal(0.0061m, run.TotalCostUsd);
        Assert.Equal(
            ("judge.v1", 5.0, 5.0),
            (run.JudgePromptVersion, run.Faithfulness, run.Relevance)
        );
        var result = Assert.Single(
            (
                await client.GetFromJsonAsync<List<EvalResultView>>(
                    $"{Runs}/{runId}/results",
                    Json,
                    Ct
                )
            )!
        );
        Assert.Equal(
            ("t-001", "The answer [1].", 1, true),
            (result.Key, result.Answer, result.HitRank, result.Passed)
        );
        Assert.Equal(
            (5, 5, "Supported by [1]."),
            (result.Faithfulness, result.Relevance, result.JudgeReason)
        );
    }

    /// <summary>Hangfire picks the job up within its polling interval; the fakes answer at once.</summary>
    private static async Task<EvalRunView> WaitUntilDoneAsync(HttpClient client, Guid runId)
    {
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (true)
        {
            var runs = (await client.GetFromJsonAsync<List<EvalRunView>>(Runs, Json, Ct))!;
            var run = runs.Single(r => r.Id == runId);
            if (
                run.Status is EvalRunStatus.Finished or EvalRunStatus.Failed
                || DateTime.UtcNow > deadline
            )
                return run;
            await Task.Delay(500, Ct);
        }
    }

    /// <summary>One section on page 4, closest to every question (the fake embeddings give one vector).</summary>
    private async Task SeedReportAsync(User owner)
    {
        var document = Document.Create(
            owner.TenantId,
            owner.Id,
            "report.pdf",
            Guid.CreateVersion7().ToString("N"),
            100,
            DateTimeOffset.UtcNow
        );
        var parent = Chunk.CreateParent(
            owner.TenantId,
            document.Id,
            0,
            "Results",
            "Revenue was $5.2m.",
            10,
            4,
            4,
            []
        );
        var child = Chunk.CreateChild(parent, 0, "Revenue was $5.2m.", 10, 4, 4, []);
        child.SetEmbedding(FixedEmbeddings.Vector, "fake-embedding");
        await api.SeedAsync(document, parent, child);
    }

    /// <summary>The Api with its eval jobs on, and fakes for everything paid.</summary>
    public sealed class Factory : ApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting("Evals:RunJobs", "true");
        }

        protected override void ConfigureFakes(IServiceCollection services)
        {
            services.RemoveAll<IEvalQueue>();
            services.AddScoped<IEvalQueue, HangfireEvalQueue>();
            services.RemoveAll<ILlmClient>();
            services.AddSingleton<ILlmClient>(new ScriptedLlm());
            services.RemoveAll<IEmbeddingService>();
            services.AddSingleton<IEmbeddingService, FixedEmbeddings>();
        }
    }
}
