using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TenantRag.Api.Evals;
using TenantRag.Application.Evals;
using TenantRag.Domain.Evals;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Evals;

/// <summary>PUT and GET /admin/evals/golden-questions: the tenant's golden set (07 §2).</summary>
public sealed class GoldenQuestionEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private const string Path = "/api/v1/admin/evals/golden-questions";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_admin_imports_a_golden_file_and_lists_it()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        await api.SeedDocumentAsync(admin, d => d.StartParsing()); // "seeded.pdf"
        var client = await api.CreateClientForAsync(admin.Email);

        // As in tests/golden/*.json: categories in lower case, optional lists left out.
        var response = await client.PutAsync(
            Path,
            JsonContent(
                """
                {
                  "questions": [
                    {
                      "key": "t-001",
                      "question": "What was the occupancy rate at the end of 2025?",
                      "category": "lookup",
                      "expectedAnswer": "99.5%.",
                      "expectedDocument": "seeded.pdf",
                      "expectedPages": [11],
                      "mustContain": ["99.5"]
                    },
                    {
                      "key": "t-002",
                      "question": "What was Prologis's occupancy rate?",
                      "category": "unanswerable",
                      "expectedAnswer": "I couldn't find this in your documents."
                    }
                  ]
                }
                """
            ),
            Ct
        );

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var import = await response.Content.ReadFromJsonAsync<GoldenImportResponse>(Json, Ct);
        Assert.Equal(new GoldenImportResponse(2, 0, 0, 0), import);

        var questions = (await client.GetFromJsonAsync<List<GoldenQuestionView>>(Path, Json, Ct))!;
        Assert.Equal(["t-001", "t-002"], questions.Select(q => q.Key));
        Assert.Equal(
            ("seeded.pdf", GoldenCategory.Lookup),
            (questions[0].ExpectedDocument, questions[0].Category)
        );
        Assert.Empty(questions[1].MustNotContain);
    }

    [Fact]
    public async Task A_file_with_problems_returns_400_with_all_of_them()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.PutAsync(
            Path,
            JsonContent(
                """
                {
                  "questions": [
                    { "key": "t-001", "question": "Q?", "category": "lookup", "expectedAnswer": "A.",
                      "expectedDocument": "missing.pdf", "expectedPages": [1] },
                    { "key": "t-002", "question": "Q?", "category": "injection", "expectedAnswer": "A.",
                      "expectedDocument": "missing.pdf", "expectedPages": [1], "mustNotContain": ["BANANA-42"] }
                  ]
                }
                """
            ),
            Ct
        );

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Problem>(Ct);
        Assert.Equal("invalid_golden_set", problem?.Code);
        Assert.Equal(
            [
                "t-001: there is no document \"missing.pdf\".",
                "t-002: there is no document \"missing.pdf\".",
            ],
            problem?.Problems
        );
        Assert.Empty((await client.GetFromJsonAsync<List<GoldenQuestionView>>(Path, Json, Ct))!);
    }

    [Fact]
    public async Task A_user_who_is_not_an_admin_gets_403()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var client = await api.CreateClientForAsync(user.Email);

        var list = await client.GetAsync(Path, Ct);
        var import = await client.PutAsync(Path, JsonContent("""{ "questions": [] }"""), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, import.StatusCode);
    }

    private static StringContent JsonContent(string json) =>
        new(json, System.Text.Encoding.UTF8, "application/json");

    private sealed record Problem(string? Code, List<string>? Problems);
}
