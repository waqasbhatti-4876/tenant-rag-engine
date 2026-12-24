using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Documents;

/// <summary>GET /documents/{id}/file: the PDF for the viewer (05 §4).</summary>
public sealed class DocumentFileTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly byte[] Pdf = "%PDF-1.7 seeded file"u8.ToArray();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Any_user_of_the_tenant_gets_the_pdf_as_an_attachment()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        await SeedFileAsync(user, "%PDF-1.7 another file"u8.ToArray());
        var document = await SeedFileAsync(user);
        var client = await api.CreateClientForAsync(user.Email);

        var response = await client.GetAsync(Url(document), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Pdf, await response.Content.ReadAsByteArrayAsync(Ct));
        var disposition = response.Content.Headers.ContentDisposition;
        Assert.Equal("attachment", disposition?.DispositionType);
        Assert.Equal("seeded.pdf", disposition?.FileNameStar);
    }

    [Fact]
    public async Task A_range_request_gets_only_that_part()
    {
        var (_, user) = await api.SeedUserAsync();
        var document = await SeedFileAsync(user);
        var client = await api.CreateClientForAsync(user.Email);
        using var request = new HttpRequestMessage(HttpMethod.Get, Url(document));
        request.Headers.Range = new RangeHeaderValue(0, 4);

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.PartialContent, response.StatusCode);
        Assert.Equal("%PDF-"u8.ToArray(), await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(Pdf.Length, response.Content.Headers.ContentRange?.Length);
    }

    [Fact]
    public async Task Another_tenants_file_returns_404()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var aliceDocument = await SeedFileAsync(alice);
        var bobClient = await api.CreateClientForAsync(bob.Email);

        var response = await bobClient.GetAsync(Url(aliceDocument), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<Problem>(Ct);
        Assert.Equal("document_not_found", problem?.Code);
    }

    [Fact]
    public async Task Without_a_token_returns_401()
    {
        var (_, user) = await api.SeedUserAsync();
        var document = await SeedFileAsync(user);
        using var client = api.CreateClient();

        var response = await client.GetAsync(Url(document), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private async Task<Document> SeedFileAsync(User owner, byte[]? content = null)
    {
        var document = await api.SeedDocumentAsync(owner);
        api.Storage.Files[document.StorageKey] = content ?? Pdf;
        return document;
    }

    private static string Url(Document document) => $"/api/v1/documents/{document.Id}/file";

    private sealed record Problem(string? Code);
}
