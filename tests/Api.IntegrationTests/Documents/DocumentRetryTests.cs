using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using TenantRag.Api.IntegrationTests;
using TenantRag.Application.Documents;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Documents;

public sealed class DocumentRetryTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(
        JsonSerializerDefaults.Web
    )
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private static void Fail(Document d)
    {
        d.StartParsing();
        d.MarkFailed("Parser was down.");
    }

    [Fact]
    public async Task An_admin_can_retry_a_failed_document()
    {
        var (tenant, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var document = await api.SeedDocumentAsync(admin, Fail);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.PostAsync($"/api/v1/documents/{document.Id}/retry", null, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Contains((tenant.Id, document.Id), api.IngestionQueue.Jobs);
        var list = await client.GetFromJsonAsync<DocumentPage>("/api/v1/documents", Json, Ct);
        var item = Assert.Single(list!.Items);
        Assert.Equal(DocumentStatus.Uploaded, item.Status);
        Assert.Null(item.Error);
    }

    [Fact]
    public async Task A_document_that_has_not_failed_returns_409()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var document = await api.SeedDocumentAsync(admin);
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.PostAsync($"/api/v1/documents/{document.Id}/retry", null, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain(api.IngestionQueue.Jobs, j => j.DocumentId == document.Id);
    }

    [Fact]
    public async Task A_normal_user_may_not_retry()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var document = await api.SeedDocumentAsync(user, Fail);
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.PostAsync($"/api/v1/documents/{document.Id}/retry", null, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Another_tenants_document_returns_404()
    {
        var (_, alice) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var (_, bob) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var aliceDocument = await api.SeedDocumentAsync(alice, Fail);
        var bobClient = await api.CreateClientForAsync(bob.Email);

        var response = await bobClient.PostAsync(
            $"/api/v1/documents/{aliceDocument.Id}/retry",
            null,
            Ct
        );

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(api.IngestionQueue.Jobs, j => j.DocumentId == aliceDocument.Id);
    }
}
