using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.EntityFrameworkCore;
using TenantRag.Api.IntegrationTests.Fakes;
using TenantRag.Api.IntegrationTests.Realtime;
using TenantRag.Api.Realtime;
using TenantRag.Application.Answers;
using TenantRag.Application.Questions;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Auth;

namespace TenantRag.Api.IntegrationTests.Realtime;

/// <summary>The whole question path through the hub: real search and database, scripted Claude (05 §6.1).</summary>
public sealed class AskStreamTests(AskApiFactory api) : IClassFixture<AskApiFactory>
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_question_streams_steps_the_answer_a_citation_and_done()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var document = await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m ", "[1", "]."]);
        await using var hub = await ConnectAsync(user);

        var events = await AskAsync(hub, "What was revenue?");

        Assert.Equal(
            ["step", "step", "step", "step", "token", "token", "token", "citation", "done"],
            events.Select(e => e.Type)
        );
        Assert.Equal(Enumerable.Range(1, events.Count), events.Select(e => e.Seq));
        Assert.Single(events.Select(e => e.MessageId).Distinct());
        Assert.Equal(
            ["rewriting", "searching", "reranking", "answering"],
            events.Take(4).Select(e => e.Data.GetProperty("name").GetString())
        );

        var citation = events[7].Data;
        Assert.Equal(1, citation.GetProperty("n").GetInt32());
        Assert.Equal(document.Id, citation.GetProperty("documentId").GetGuid());
        Assert.Equal("seeded.pdf", citation.GetProperty("fileName").GetString());
        Assert.Equal(7, citation.GetProperty("page").GetInt32());
        Assert.Equal(1, citation.GetProperty("boundingBoxes").GetArrayLength());

        var done = events[8].Data;
        Assert.Equal(events[8].MessageId, done.GetProperty("messageId").GetGuid());
        Assert.Equal("lookup", done.GetProperty("route").GetString());
        Assert.Equal(0.0041m, done.GetProperty("costUsd").GetDecimal()); // plan + embedding + answer
        Assert.NotEqual(Guid.Empty, done.GetProperty("sessionId").GetGuid()); // a new chat
    }

    [Fact]
    public async Task The_answer_and_what_it_cost_are_saved_before_done()
    {
        var (_, user) = await api.SeedUserAsync();
        var document = await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m [1]", " and costs fell [7]."]);
        await using var hub = await ConnectAsync(user);

        var events = await AskAsync(hub, "What was revenue?");

        var done = events[^1].Data;
        var messageId = done.GetProperty("messageId").GetGuid();
        var sessionId = done.GetProperty("sessionId").GetGuid();
        var (messages, citations, calls) = await api.QueryAsync(async db =>
            (
                await db
                    .Messages.IgnoreQueryFilters()
                    .Where(m => m.SessionId == sessionId)
                    .OrderBy(m => m.CreatedAt)
                    .ToListAsync(Ct),
                await db
                    .MessageCitations.IgnoreQueryFilters()
                    .Where(c => c.MessageId == messageId)
                    .ToListAsync(Ct),
                await db
                    .LlmCalls.IgnoreQueryFilters()
                    .Where(c => c.MessageId == messageId)
                    .ToListAsync(Ct)
            )
        );

        Assert.Equal(
            ["What was revenue?", "Revenue was $5.2m [1] and costs fell."],
            messages.Select(m => m.Content)
        );
        Assert.Equal(messageId, messages[1].Id);
        var citation = Assert.Single(citations); // [7] pointed to no source
        Assert.Equal((1, document.Id, 7), (citation.Ordinal, citation.DocumentId, citation.Page));
        Assert.Equal(
            ["Answer", "EmbedQuery", "Route"],
            calls.Select(c => c.Purpose.ToString()).Order()
        );
        Assert.Equal(0.0041m, calls.Sum(c => c.CostUsd));
        Assert.All(calls, c => Assert.Equal(user.TenantId, c.TenantId));
    }

    [Fact]
    public async Task A_follow_up_in_the_same_chat_sees_the_earlier_messages()
    {
        var (_, user) = await api.SeedUserAsync();
        await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);
        await using var hub = await ConnectAsync(user);
        var first = await AskAsync(hub, "What was revenue in 2024?");
        var chat = first[^1].Data.GetProperty("sessionId").GetGuid();

        var second = await AskAsync(hub, "and in 2023?", chat);

        Assert.Equal("done", second[^1].Type);
        Assert.Equal(chat, second[^1].Data.GetProperty("sessionId").GetGuid());
        Assert.Contains(
            "User: What was revenue in 2024?\nAssistant: Revenue was $5.2m [1].",
            api.Llm.LastPlanMessage,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Nobody_else_can_continue_a_chat()
    {
        var (tenant, alice) = await api.SeedUserAsync();
        await SeedReportAsync(alice);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);
        await using var aliceHub = await ConnectAsync(alice);
        var chat = (await AskAsync(aliceHub, "What was revenue?"))[^1]
            .Data.GetProperty("sessionId")
            .GetGuid();
        var carol = User.Create( // same tenant, another user
            tenant.Id,
            $"carol-{Guid.CreateVersion7():N}@test.demo",
            new PasswordHasher().Hash(ApiFactory.Password),
            "Carol",
            UserRole.TenantUser,
            DateTimeOffset.UtcNow
        );
        await api.SeedAsync(carol);
        await using var carolHub = await ConnectAsync(carol);

        var events = await AskAsync(carolHub, "and in 2023?", chat);

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AskError.InvalidRequest, error.Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Only_admins_see_the_cost()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantUser);
        await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);
        await using var hub = await ConnectAsync(user);

        var events = await AskAsync(hub, "What was revenue?");

        var done = events[^1];
        Assert.Equal("done", done.Type);
        Assert.Equal(JsonValueKind.Null, done.Data.GetProperty("costUsd").ValueKind);
    }

    [Fact]
    public async Task A_question_never_finds_another_tenants_documents()
    {
        var (_, alice) = await api.SeedUserAsync();
        var (_, bob) = await api.SeedUserAsync();
        await SeedReportAsync(alice); // the perfect match for any question, but Alice's
        api.Llm.Reset(["Should not be asked [1]."]);
        await using var hub = await ConnectAsync(bob);

        var events = await AskAsync(hub, "What was revenue?");

        Assert.Equal(["step", "step", "step", "token", "done"], events.Select(e => e.Type));
        Assert.Equal(AnswerPrompt.NotFound, events[3].Data.GetProperty("text").GetString());
    }

    [Fact]
    public async Task Stop_cancels_the_claude_call()
    {
        var (_, user) = await api.SeedUserAsync();
        await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was "], hang: true);
        await using var hub = await ConnectAsync(user);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var item in Stream(hub, "What was revenue?", stop.Token))
            {
                if (item.Type == "token")
                    await stop.CancelAsync(); // the user pressed Stop
            }
        });

        await api.Llm.Cancelled.Task.WaitAsync(Timeout, Ct);
    }

    [Fact]
    public async Task A_retry_gets_the_answer_saved_meanwhile_again_at_no_cost()
    {
        var (_, user) = await api.SeedUserAsync(UserRole.TenantAdmin);
        var document = await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);
        var clientMessageId = Guid.CreateVersion7();
        List<Envelope> first;
        await using (var lost = await ConnectAsync(user))
            first = await AskAsync(lost, "What was revenue?", clientMessageId: clientMessageId);
        api.Llm.Reset(["Should not be asked [1]."]);
        await using var hub = await ConnectAsync(user); // connected again

        var events = await AskAsync(hub, "What was revenue?", clientMessageId: clientMessageId);

        Assert.Equal(["token", "citation", "done"], events.Select(e => e.Type));
        Assert.Equal([1, 2, 3], events.Select(e => e.Seq));
        Assert.All(events, e => Assert.Equal(first[^1].MessageId, e.MessageId));
        Assert.Equal("Revenue was $5.2m [1].", events[0].Data.GetProperty("text").GetString());
        Assert.Equal(document.Id, events[1].Data.GetProperty("documentId").GetGuid());
        var done = events[2].Data;
        var sessionId = first[^1].Data.GetProperty("sessionId").GetGuid();
        Assert.Equal(sessionId, done.GetProperty("sessionId").GetGuid());
        Assert.Equal(first[^1].MessageId, done.GetProperty("messageId").GetGuid());
        Assert.Equal(0.0041m, done.GetProperty("costUsd").GetDecimal()); // what it cost the first time
        Assert.Equal("lookup", done.GetProperty("route").GetString());
        var (messages, calls) = await api.QueryAsync(async db =>
            (
                await db
                    .Messages.IgnoreQueryFilters()
                    .CountAsync(m => m.SessionId == sessionId, Ct),
                await db
                    .LlmCalls.IgnoreQueryFilters()
                    .CountAsync(c => c.TenantId == user.TenantId, Ct)
            )
        );
        Assert.Equal((2, 3), (messages, calls)); // saved once, paid once
    }

    [Fact]
    public async Task A_retry_of_an_answer_that_was_not_saved_is_answered()
    {
        var (_, user) = await api.SeedUserAsync();
        await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was "], hang: true);
        var clientMessageId = Guid.CreateVersion7();
        await using var hub = await ConnectAsync(user);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (
                var item in Stream(
                    hub,
                    "What was revenue?",
                    stop.Token,
                    clientMessageId: clientMessageId
                )
            )
            {
                if (item.Type == "token")
                    await stop.CancelAsync(); // the connection dropped mid-answer
            }
        });
        await api.Llm.Cancelled.Task.WaitAsync(Timeout, Ct);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);

        var events = await AskAsync(hub, "What was revenue?", clientMessageId: clientMessageId);

        Assert.Equal("step", events[0].Type); // answered from the start
        Assert.Equal("done", events[^1].Type);
    }

    [Fact]
    public async Task A_blank_question_gets_an_error_event()
    {
        var (_, user) = await api.SeedUserAsync();
        await using var hub = await ConnectAsync(user);

        var events = await AskAsync(hub, "   ");

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AskError.InvalidRequest, error.Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_eleventh_question_in_a_minute_is_refused()
    {
        var (_, user) = await api.SeedUserAsync();
        await using var hub = await ConnectAsync(user);
        for (var i = 0; i < 10; i++)
            await AskAsync(hub, "   "); // blank questions count too, and cost nothing

        var events = await AskAsync(hub, "What was revenue?");

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AskError.RateLimited, error.Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task A_tenant_that_used_up_its_budget_gets_no_answer()
    {
        var (tenant, user) = await api.SeedUserAsync(); // a budget of $10
        await api.SeedAsync(
            LlmCall.Create(
                tenant.Id,
                LlmPurpose.Answer,
                "sonnet",
                900,
                60,
                10.00m,
                1500,
                DateTimeOffset.UtcNow
            )
        );
        await using var hub = await ConnectAsync(user);

        var events = await AskAsync(hub, "What was revenue?");

        var error = Assert.Single(events);
        Assert.Equal("error", error.Type);
        Assert.Equal(AskError.BudgetExceeded, error.Data.GetProperty("code").GetString());
    }

    [Fact]
    public async Task The_trace_has_the_route_and_counts_but_not_the_question()
    {
        var (_, user) = await api.SeedUserAsync();
        await SeedReportAsync(user);
        api.Llm.Reset(["Revenue was $5.2m [1]."]);
        await using var hub = await ConnectAsync(user);
        var question = "What was revenue " + Guid.NewGuid() + "?";

        await AskAsync(hub, question);

        // The exporter is shared with the other tests: no "ask" span at all may carry the question.
        var spans = await WaitForAskSpansAsync();
        Assert.Contains(spans, s =>
            s.GetTagItem("ask.route") as string == "Lookup"
            && (int?)s.GetTagItem("ask.sources") == 1
        );
        Assert.DoesNotContain(spans, s =>
            s.TagObjects.Any(t =>
                t.Value?.ToString()?.Contains(question, StringComparison.Ordinal) == true
            )
        );
    }

    /// <summary>A document with one section (parent) and one passage (child) that matches every question.</summary>
    private async Task<Domain.Documents.Document> SeedReportAsync(User owner)
    {
        var document = await api.SeedDocumentAsync(owner);
        var parent = Chunk.CreateParent(
            owner.TenantId,
            document.Id,
            0,
            "Results",
            "Revenue was $5.2 million in 2024.",
            10,
            7,
            7,
            [new BoundingBox(7, 72, 400, 450, 90)]
        );
        var child = Chunk.CreateChild(
            parent,
            0,
            "Revenue was $5.2 million in 2024.",
            10,
            7,
            7,
            [new BoundingBox(7, 72, 400, 450, 30)]
        );
        child.SetEmbedding(FixedEmbeddings.Vector, "fake-embedding");
        await api.SeedAsync(parent, child);
        return document;
    }

    private async Task<HubConnection> ConnectAsync(User user)
    {
        var hub = api.CreateHubConnection(await api.LoginAsync(user.Email));
        await hub.StartAsync(Ct);
        return hub;
    }

    private async Task<List<Envelope>> AskAsync(
        HubConnection hub,
        string question,
        Guid? sessionId = null,
        Guid? clientMessageId = null
    )
    {
        var events = new List<Envelope>();
        await foreach (var item in Stream(hub, question, Ct, sessionId, clientMessageId))
            events.Add(item);
        return events;
    }

    /// <summary>Asks once. Each question gets its own clientMessageId, unless it is a retry.</summary>
    private static IAsyncEnumerable<Envelope> Stream(
        HubConnection hub,
        string question,
        CancellationToken cancellationToken,
        Guid? sessionId = null,
        Guid? clientMessageId = null
    )
    {
        return hub.StreamAsync<Envelope>(
            "Ask",
            new AskRequest(question, sessionId, clientMessageId ?? Guid.CreateVersion7()),
            cancellationToken
        );
    }

    private async Task<List<Activity>> WaitForAskSpansAsync()
    {
        for (var i = 0; i < 50; i++)
        {
            var spans = api.Spans.ToArray().Where(s => s.OperationName == "ask").ToList();
            if (spans.Count > 0)
                return spans;
            await Task.Delay(100, Ct);
        }
        throw new TimeoutException("No ask span was exported.");
    }

    private sealed record Envelope(string Type, Guid MessageId, int Seq, JsonElement Data);
}
