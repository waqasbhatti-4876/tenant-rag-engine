using System.Text.Json;

namespace TenantRag.Api.IntegrationTests.OpenApi;

/// <summary>
/// The Angular app's API types are generated from this document (06 §1), so it must name every
/// response body, and numbers must be plain numbers (not "number | string").
/// </summary>
public sealed class OpenApiDocumentTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    [Theory]
    [InlineData("/api/v1/auth/login", "post", "200", "LoginResponse")]
    [InlineData("/api/v1/auth/me", "get", "200", "UserResponse")]
    [InlineData("/api/v1/documents", "get", "200", "DocumentPage")]
    [InlineData("/api/v1/documents", "post", "202", "UploadResponse")]
    [InlineData("/api/v1/auth/demo-accounts", "get", "200", "DemoAccountsResponse")]
    [InlineData("/api/v1/auth/demo-login", "post", "200", "LoginResponse")]
    [InlineData("/api/v1/admin/usage", "get", "200", "UsageReport")]
    [InlineData("/api/v1/admin/api-keys", "get", "200", "ApiKeysStatus")]
    [InlineData("/api/v1/admin/evals/golden-questions", "put", "200", "GoldenImportResponse")]
    [InlineData("/api/v1/admin/evals/runs", "post", "202", "StartRunResponse")]
    public async Task Each_endpoint_names_its_response(
        string path,
        string method,
        string status,
        string schema
    )
    {
        var document = await GetDocumentAsync();

        var reference = document
            .GetProperty("paths")
            .GetProperty(path)
            .GetProperty(method)
            .GetProperty("responses")
            .GetProperty(status)
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString();

        Assert.Equal($"#/components/schemas/{schema}", reference);
    }

    [Theory]
    [InlineData("/api/v1/chat/sessions", "ChatSessionSummary")]
    [InlineData("/api/v1/chat/sessions/{id}/messages", "ChatHistoryMessage")]
    [InlineData("/api/v1/admin/evals/golden-questions", "GoldenQuestionView")]
    [InlineData("/api/v1/admin/evals/runs", "EvalRunView")]
    [InlineData("/api/v1/admin/evals/runs/{id}/results", "EvalResultView")]
    public async Task Each_list_names_its_items(string path, string schema)
    {
        var document = await GetDocumentAsync();

        var reference = document
            .GetProperty("paths")
            .GetProperty(path)
            .GetProperty("get")
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/json")
            .GetProperty("schema")
            .GetProperty("items")
            .GetProperty("$ref")
            .GetString();

        Assert.Equal($"#/components/schemas/{schema}", reference);
    }

    [Fact]
    public async Task The_document_file_is_a_pdf()
    {
        var document = await GetDocumentAsync();

        var schema = document
            .GetProperty("paths")
            .GetProperty("/api/v1/documents/{id}/file")
            .GetProperty("get")
            .GetProperty("responses")
            .GetProperty("200")
            .GetProperty("content")
            .GetProperty("application/pdf")
            .GetProperty("schema")
            .GetProperty("$ref")
            .GetString();

        Assert.Equal("#/components/schemas/Stream", schema); // type string, format binary
    }

    [Fact]
    public async Task Numbers_are_numbers()
    {
        var document = await GetDocumentAsync();

        var expiresIn = document
            .GetProperty("components")
            .GetProperty("schemas")
            .GetProperty("LoginResponse")
            .GetProperty("properties")
            .GetProperty("expiresIn")
            .GetProperty("type");

        Assert.Equal("integer", expiresIn.GetString());
    }

    private async Task<JsonElement> GetDocumentAsync()
    {
        using var client = api.CreateClient();
        var json = await client.GetStringAsync(
            "/openapi/v1.json",
            TestContext.Current.CancellationToken
        );
        return JsonDocument.Parse(json).RootElement;
    }
}
