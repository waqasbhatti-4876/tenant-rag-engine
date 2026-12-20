using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR.Client;
using TenantRag.Api.Documents;
using TenantRag.Api.IntegrationTests;
using TenantRag.Api.Realtime;
using TenantRag.Application.Documents;
using TenantRag.Domain.Documents;

namespace TenantRag.Api.IntegrationTests.Realtime;

/// <summary>The whole path: NOTIFY → listener → SignalR group → client (08 §7: no events across tenants).</summary>
public sealed class ChatHubTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Status_changes_reach_only_the_connections_of_their_own_tenant()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync();
        await using var aliceHub = api.CreateHubConnection(await api.LoginAsync(alice.Email));
        await using var bobHub = api.CreateHubConnection(await api.LoginAsync(bob.Email));
        var aliceInbox = Inbox(aliceHub);
        var bobInbox = Inbox(bobHub);
        await aliceHub.StartAsync(Ct);
        await bobHub.StartAsync(Ct);
        await api.WaitForStatusListenerAsync();

        var aliceDocument = Guid.CreateVersion7();
        var bobDocument = Guid.CreateVersion7();
        await api.AnnounceAsync(
            new DocumentStatusChanged(
                alice.TenantId,
                aliceDocument,
                DocumentStatus.Embedding,
                0.6,
                null
            )
        );
        await api.AnnounceAsync(
            new DocumentStatusChanged(
                bob.TenantId,
                bobDocument,
                DocumentStatus.Failed,
                null,
                "Parser down"
            )
        );

        Assert.Equal(
            new DocumentStatusMessage(aliceDocument, DocumentStatus.Embedding, 0.6, null),
            await aliceInbox.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct)
        );
        Assert.Equal(
            new DocumentStatusMessage(bobDocument, DocumentStatus.Failed, null, "Parser down"),
            await bobInbox.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct)
        );

        // Neither got the other's event (it would have come right after their own).
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(aliceInbox.TryRead(out _));
        Assert.False(bobInbox.TryRead(out _));
    }

    [Fact]
    public async Task An_upload_is_announced_to_the_tenant()
    {
        var (_, user) = await api.SeedUserAsync();
        var client = await api.CreateClientForAsync(user.Email);
        await using var hub = api.CreateHubConnection(await api.LoginAsync(user.Email));
        var inbox = Inbox(hub);
        await hub.StartAsync(Ct);
        await api.WaitForStatusListenerAsync();

        var response = await client.PostAsync("/api/v1/documents", PdfForm(), Ct);
        var uploaded = await response.Content.ReadFromJsonAsync<UploadResponse>(Json, Ct);

        var message = await inbox.ReadAsync(Ct).AsTask().WaitAsync(Timeout, Ct);
        Assert.Equal((uploaded!.Id, DocumentStatus.Uploaded), (message.DocumentId, message.Status));
    }

    [Fact]
    public async Task A_connection_without_a_token_is_refused()
    {
        await using var hub = api.CreateHubConnection(accessToken: null);

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => hub.StartAsync(Ct));

        Assert.Equal(HttpStatusCode.Unauthorized, error.StatusCode);
    }

    [Fact]
    public async Task The_hub_accepts_the_token_from_the_query_string()
    {
        // What a browser WebSocket does: it cannot send an Authorization header.
        var (_, user) = await api.SeedUserAsync();
        var token = await api.LoginAsync(user.Email);
        using var client = api.CreateClient();

        var withToken = await client.PostAsync(
            $"{ChatHub.Path}/negotiate?negotiateVersion=1&access_token={token}",
            null,
            Ct
        );
        var withoutToken = await client.PostAsync(
            $"{ChatHub.Path}/negotiate?negotiateVersion=1",
            null,
            Ct
        );

        Assert.Equal(HttpStatusCode.OK, withToken.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, withoutToken.StatusCode);
    }

    [Fact]
    public async Task The_query_string_token_is_ignored_outside_the_hub()
    {
        // Tokens in URLs leak into logs and browser history, so the REST endpoints don't accept them.
        var (_, user) = await api.SeedUserAsync();
        var token = await api.LoginAsync(user.Email);
        using var client = api.CreateClient();

        var response = await client.GetAsync($"/api/v1/documents?access_token={token}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Collects the documentStatus events this connection receives.</summary>
    private static ChannelReader<DocumentStatusMessage> Inbox(HubConnection hub)
    {
        var inbox = Channel.CreateUnbounded<DocumentStatusMessage>();
        hub.On<DocumentStatusMessage>(ChatHub.DocumentStatusMethod, message =>
            inbox.Writer.TryWrite(message)
        );
        return inbox.Reader;
    }

    private static MultipartFormDataContent PdfForm()
    {
        var file = new ByteArrayContent([.. "%PDF-1.7\n"u8, .. Guid.NewGuid().ToByteArray()]);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        return new MultipartFormDataContent { { file, "file", "report.pdf" } };
    }
}
