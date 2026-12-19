using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

using Microsoft.AspNetCore.Mvc;

using TenantRag.Api.Documents;
using TenantRag.Application.Documents;
using TenantRag.Domain.Documents;

namespace TenantRag.Api.IntegrationTests.Documents;

public sealed class DocumentEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Same JSON rules as the Api: camelCase, enums as text ("Uploaded").</summary>
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task Upload_accepts_a_pdf_and_stores_it_under_the_tenant()
    {
        var (tenant, user) = await api.SeedUserAsync();
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.PostAsync("/api/v1/documents", PdfForm("report.pdf"), Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<UploadResponse>(Json, Ct);
        Assert.Equal(DocumentStatus.Uploaded, body!.Status);
        Assert.True(api.Storage.Files.ContainsKey($"tenants/{tenant.Id}/documents/{body.Id}.pdf"));
        Assert.Contains((tenant.Id, body.Id), api.IngestionQueue.Jobs);
    }

    [Fact]
    public async Task Same_file_twice_returns_409_with_the_existing_id()
    {
        var (_, user) = await api.SeedUserAsync();
        var client = await api.CreateClientForAsync(user.Email);
        var content = UniquePdfBytes();

        var first = await client.PostAsync("/api/v1/documents", PdfForm("a.pdf", content), Ct);
        var second = await client.PostAsync(
            "/api/v1/documents",
            PdfForm("renamed.pdf", content),
            Ct
        );

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var firstId = (await first.Content.ReadFromJsonAsync<UploadResponse>(Json, Ct))!.Id;
        var problem = await second.Content.ReadFromJsonAsync<ProblemDetails>(Json, Ct);
        Assert.Equal(firstId.ToString(), problem!.Extensions["existingDocumentId"]!.ToString());
    }

    [Fact]
    public async Task Another_tenant_can_upload_the_same_file()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync();
        var content = UniquePdfBytes();

        var aliceResponse = await (await api.CreateClientForAsync(alice.Email)).PostAsync(
            "/api/v1/documents",
            PdfForm("a.pdf", content),
            Ct
        );
        var bobResponse = await (await api.CreateClientForAsync(bob.Email)).PostAsync(
            "/api/v1/documents",
            PdfForm("a.pdf", content),
            Ct
        );

        Assert.Equal(HttpStatusCode.Accepted, aliceResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, bobResponse.StatusCode);
    }

    [Fact]
    public async Task A_file_that_is_not_a_pdf_returns_415_even_with_a_pdf_name()
    {
        var (_, user) = await api.SeedUserAsync();
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.PostAsync(
            "/api/v1/documents",
            PdfForm("invoice.pdf", Encoding.UTF8.GetBytes("MZ this si really an exe")),
            Ct
        );

        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
    }

    [Fact]
    public async Task List_shows_only_the_tenants_own_documents()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync();
        var aliceClient = await api.CreateClientForAsync(alice.Email);
        var bobClient = await api.CreateClientForAsync(bob.Email);

        await aliceClient.PostAsync("/api/v1/documents", PdfForm("alice-secret.pdf"), Ct);

        var bobList = await bobClient.GetFromJsonAsync<DocumentPage>("/api/v1/documents", Json, Ct);
        var aliceList = await aliceClient.GetFromJsonAsync<DocumentPage>(
            "/api/v1/documents",
            Json,
            Ct
        );

        Assert.Equal(0, bobList!.Total);
        Assert.Equal("alice-secret.pdf", Assert.Single(aliceList!.Items).FileName);
    }

    [Fact]
    public async Task Upload_without_a_token_returns_401()
    {
        var response = await api.CreateClient()
            .PostAsync("/api/v1/documents", PdfForm("a.pdf"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>A tiny fake PDF: the real signature plus random bytes, so every call gives a different SHA-256.</summary>
    private static byte[] UniquePdfBytes() => [.. "%PDF-1.7\n"u8, .. Guid.NewGuid().ToByteArray()];

    private static MultipartFormDataContent PdfForm(string fileName, byte[]? content = null)
    {
        var file = new ByteArrayContent(content ?? UniquePdfBytes());
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", fileName } };
    }
}
