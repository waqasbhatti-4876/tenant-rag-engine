using System.Net;
using System.Text.Json;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Users;

namespace TenantRag.Api.IntegrationTests.Chat;

public sealed class ChatEndpointsTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_lists_their_chats_and_loads_one_with_its_sources()
    {
        var (_, user) = await api.SeedUserAsync();
        var chat = await SeedChatAsync(user);
        var client = await api.CreateClientForAsync(user.Email);

        var sessions = await GetJsonAsync(client, "/api/v1/chat/sessions");
        var messages = await GetJsonAsync(client, $"/api/v1/chat/sessions/{chat}/messages");

        var session = Assert.Single(sessions.EnumerateArray());
        Assert.Equal(chat, session.GetProperty("id").GetGuid());
        Assert.Equal("What was revenue?", session.GetProperty("title").GetString());

        Assert.Equal(
            ["User", "Assistant"],
            messages.EnumerateArray().Select(m => m.GetProperty("role").GetString())
        );
        var citation = messages[1].GetProperty("citations")[0];
        Assert.Equal(1, citation.GetProperty("n").GetInt32());
        Assert.Equal("seeded.pdf", citation.GetProperty("fileName").GetString());
        Assert.Equal(4, citation.GetProperty("page").GetInt32());
        Assert.Equal(72, citation.GetProperty("boundingBoxes")[0].GetProperty("x").GetDouble());
        Assert.Equal("Revenue was $5.2m.", citation.GetProperty("snippet").GetString());
    }

    [Fact]
    public async Task Another_tenants_chat_returns_404_and_stays()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync();
        var chat = await SeedChatAsync(alice);
        var bobClient = await api.CreateClientForAsync(bob.Email);

        var load = await bobClient.GetAsync($"/api/v1/chat/sessions/{chat}/messages", Ct);
        var delete = await bobClient.DeleteAsync($"/api/v1/chat/sessions/{chat}", Ct);

        Assert.Equal(
            (HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (load.StatusCode, delete.StatusCode)
        );
        Assert.Contains("chat_not_found", await load.Content.ReadAsStringAsync(Ct));
        Assert.Empty((await GetJsonAsync(bobClient, "/api/v1/chat/sessions")).EnumerateArray());
        var aliceClient = await api.CreateClientForAsync(alice.Email);
        var stillThere = await aliceClient.GetAsync($"/api/v1/chat/sessions/{chat}/messages", Ct);
        Assert.Equal(HttpStatusCode.OK, stillThere.StatusCode);
    }

    [Fact]
    public async Task A_deleted_chat_is_gone()
    {
        var (_, user) = await api.SeedUserAsync();
        var chat = await SeedChatAsync(user);
        var client = await api.CreateClientForAsync(user.Email);

        var delete = await client.DeleteAsync($"/api/v1/chat/sessions/{chat}", Ct);
        var load = await client.GetAsync($"/api/v1/chat/sessions/{chat}/messages", Ct);

        Assert.Equal(
            (HttpStatusCode.NoContent, HttpStatusCode.NotFound),
            (delete.StatusCode, load.StatusCode)
        );
        Assert.Empty((await GetJsonAsync(client, "/api/v1/chat/sessions")).EnumerateArray());
    }

    [Fact]
    public async Task Signed_out_gets_401()
    {
        using var client = api.CreateClient();

        var response = await client.GetAsync("/api/v1/chat/sessions", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>One question and its answer citing a seeded document, put straight into the database.</summary>
    private async Task<Guid> SeedChatAsync(User user)
    {
        var document = await api.SeedDocumentAsync(user);
        var section = Chunk.CreateParent(
            user.TenantId,
            document.Id,
            0,
            null,
            "Revenue was $5.2m.",
            5,
            4,
            4,
            []
        );
        var box = new BoundingBox(4, 72, 400, 450, 90);
        var passage = Chunk.CreateChild(section, 0, "Revenue was $5.2m.", 5, 4, 4, [box]);
        var now = DateTimeOffset.UtcNow;
        var session = ChatSession.Start(
            Guid.CreateVersion7(),
            user.TenantId,
            user.Id,
            "What was revenue?",
            now
        );
        var question = Message.FromUser(user.TenantId, session.Id, "What was revenue?", null, now);
        var answer = Message.FromAssistant(
            Guid.CreateVersion7(),
            user.TenantId,
            session.Id,
            "Revenue was $5.2m [1].",
            "Lookup",
            "answer.v1",
            now.AddSeconds(2)
        );
        var citation = MessageCitation.Create(
            user.TenantId,
            answer.Id,
            1,
            passage.Id,
            document.Id,
            4,
            [box]
        );

        await api.SeedAsync(section, passage, session, question, answer, citation);
        return session.Id;
    }

    private static async Task<JsonElement> GetJsonAsync(HttpClient client, string path)
    {
        var json = await client.GetStringAsync(path, Ct);
        return JsonDocument.Parse(json).RootElement;
    }
}
