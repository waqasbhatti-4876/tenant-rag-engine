using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TenantRag.Application.Documents;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Documents;

public sealed class DocumentDeleteTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    [Fact]
    public async Task An_admin_deletes_a_document_with_its_chunks_and_the_file_goes_later()
    {
        var (_, admin) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var document = await api.SeedDocumentAsync(admin);
        var section = Chunk.CreateParent(
            admin.TenantId,
            document.Id,
            0,
            null,
            "Text.",
            1,
            1,
            1,
            []
        );
        await api.SeedAsync(section, Chunk.CreateChild(section, 0, "Text.", 1, 1, 1, []));
        var client = await api.CreateClientForAsync(admin.Email);

        var response = await client.DeleteAsync($"/api/v1/documents/{document.Id}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var list = await client.GetFromJsonAsync<DocumentPage>("/api/v1/documents", Json, Ct);
        Assert.Empty(list!.Items);
        var chunksLeft = await api.QueryAsync(db =>
            db.Chunks.IgnoreQueryFilters().CountAsync(c => c.DocumentId == document.Id, Ct)
        );
        Assert.Equal(0, chunksLeft);
        Assert.Contains(document.StorageKey, api.IngestionQueue.FileDeletions);
    }

    [Fact]
    public async Task A_normal_user_may_not_delete()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        var document = await api.SeedDocumentAsync(user);
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.DeleteAsync($"/api/v1/documents/{document.Id}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.DoesNotContain(document.StorageKey, api.IngestionQueue.FileDeletions);
    }

    [Fact]
    public async Task Another_tenants_document_returns_404_and_stays()
    {
        var (_, alice) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var (_, bob) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var aliceDocument = await api.SeedDocumentAsync(alice);
        var bobClient = await api.CreateClientForAsync(bob.Email);

        var response = await bobClient.DeleteAsync($"/api/v1/documents/{aliceDocument.Id}", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var stillThere = await api.QueryAsync(db =>
            db.Documents.IgnoreQueryFilters().AnyAsync(d => d.Id == aliceDocument.Id, Ct)
        );
        Assert.True(stillThere);
        Assert.DoesNotContain(aliceDocument.StorageKey, api.IngestionQueue.FileDeletions);
    }
}
