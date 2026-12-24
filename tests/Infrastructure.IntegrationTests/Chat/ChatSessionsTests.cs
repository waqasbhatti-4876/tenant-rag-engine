using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Answers;
using TenantRag.Application.Chat;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Domain.Chat;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;

namespace TenantRag.Infrastructure.IntegrationTests.Chat;

public sealed class ChatSessionsTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly BoundingBox Box = new(4, 72, 400, 450, 90);

    private Tenant _acme = null!;
    private Tenant _globex = null!;
    private User _alice = null!;
    private User _carol = null!;
    private User _bob = null!;
    private Document _report = null!;
    private Chunk _section = null!;
    private Chunk _passage = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _acme = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        _globex = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        _alice = NewUser(_acme, "alice");
        _carol = NewUser(_acme, "carol"); // same tenant, another user
        _bob = NewUser(_globex, "bob");
        _report = Document.Create(_acme.Id, _alice.Id, "report.pdf", "aaa", 100, Now);
        _section = Chunk.CreateParent(
            _acme.Id,
            _report.Id,
            0,
            "Results",
            "Revenue was $5.2m.",
            10,
            3,
            4,
            []
        );
        _passage = Chunk.CreateChild(_section, 0, "Revenue was $5.2m.", 10, 4, 4, [Box]);

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, _globex, _alice, _carol, _bob, _report, _section, _passage);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task A_user_sees_only_their_own_chats_newest_first()
    {
        var first = await AskAsync(_alice, null, "What was revenue?", Now);
        var second = await AskAsync(_alice, null, "Who is the CEO?", Now.AddHours(1));
        await AskAsync(_carol, null, "Carol's question", Now.AddHours(2));

        var all = await AsAcme(s => s.ListAsync(_alice.Id, 50, Ct));
        var newest = await AsAcme(s => s.ListAsync(_alice.Id, 1, Ct));

        Assert.Equal(
            [
                new ChatSessionSummary(second, "Who is the CEO?", Now.AddHours(1)),
                new ChatSessionSummary(first, "What was revenue?", Now),
            ],
            all
        );
        Assert.Equal([second], newest.Select(s => s.Id));
    }

    [Fact]
    public async Task A_chat_loads_in_order_with_the_sources_of_each_answer()
    {
        // The first answer is saved at the same moment as its question: it still comes second.
        var session = await AskAsync(_alice, null, "What was revenue?", Now, answeredAt: Now);
        await AskAsync(_alice, session, "And in 2023?", Now.AddMinutes(1));

        var messages = await AsAcme(s => s.LoadMessagesAsync(session, _alice.Id, Ct));

        Assert.NotNull(messages);
        Assert.Equal(
            [
                (MessageRole.User, "What was revenue?"),
                (MessageRole.Assistant, "Answer to What was revenue? [1]."),
                (MessageRole.User, "And in 2023?"),
                (MessageRole.Assistant, "Answer to And in 2023? [1]."),
            ],
            messages.Select(m => (m.Role, m.Content))
        );
        Assert.Empty(messages[0].Citations);
        var citation = Assert.Single(messages[1].Citations);
        Assert.Equal(
            (1, _report.Id, "report.pdf", 4, "Revenue was $5.2m."),
            (citation.N, citation.DocumentId, citation.FileName, citation.Page, citation.Snippet)
        );
        Assert.Equal([Box], citation.BoundingBoxes);
    }

    [Fact]
    public async Task A_long_section_is_cut_as_in_the_live_answer()
    {
        var text = string.Join(' ', Enumerable.Repeat("Revenue grew again.", 20));
        var longSection = Chunk.CreateParent(_acme.Id, _report.Id, 1, null, text, 80, 5, 5, []);
        var passage = Chunk.CreateChild(longSection, 0, "Revenue grew again.", 4, 5, 5, [Box]);
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(longSection, passage);
            await migrator.SaveChangesAsync(Ct);
        }
        var source = new Source(
            1,
            _report.Id,
            "report.pdf",
            5,
            5,
            text,
            [new SourceMatch(passage.Id, [Box])]
        );
        var session = await AskAsync(_alice, null, "Growth?", Now, source: source);

        var messages = await AsAcme(s => s.LoadMessagesAsync(session, _alice.Id, Ct));

        var snippet = Assert.Single(messages![1].Citations).Snippet;
        Assert.Equal(Citation.From(source).Snippet, snippet);
        Assert.EndsWith("…", snippet);
    }

    [Fact]
    public async Task Nobody_else_can_load_a_chat_not_even_in_the_same_tenant()
    {
        var session = await AskAsync(_alice, null, "What was revenue?", Now);

        var carol = await AsAcme(s => s.LoadMessagesAsync(session, _carol.Id, Ct));
        var bob = await As(_globex, s => s.LoadMessagesAsync(session, _bob.Id, Ct));
        // Bob with Alice's user id: the tenant filter and RLS still hide Acme's rows.
        var bobAsAlice = await As(_globex, s => s.LoadMessagesAsync(session, _alice.Id, Ct));

        Assert.Null(carol);
        Assert.Null(bob);
        Assert.Null(bobAsAlice);
    }

    [Fact]
    public async Task A_deleted_document_leaves_its_citation_as_source_removed()
    {
        var session = await AskAsync(_alice, null, "What was revenue?", Now);
        await using (var migrator = db.CreateMigrationContext())
        {
            await migrator
                .Documents.IgnoreQueryFilters()
                .Where(d => d.Id == _report.Id)
                .ExecuteDeleteAsync(Ct);
        }

        var messages = await AsAcme(s => s.LoadMessagesAsync(session, _alice.Id, Ct));

        var citation = Assert.Single(messages![1].Citations);
        Assert.Equal(new SavedCitation(1, null, null, 4, citation.BoundingBoxes, null), citation);
        Assert.Equal([Box], citation.BoundingBoxes);
    }

    [Fact]
    public async Task Only_the_owner_deletes_a_chat_and_its_messages_go_with_it()
    {
        var session = await AskAsync(_alice, null, "What was revenue?", Now);

        var byCarol = await AsAcme(s => s.DeleteAsync(session, _carol.Id, Ct));
        var byAlice = await AsAcme(s => s.DeleteAsync(session, _alice.Id, Ct));
        var again = await AsAcme(s => s.DeleteAsync(session, _alice.Id, Ct));

        Assert.Equal((false, true, false), (byCarol, byAlice, again));
        await using var check = db.CreateMigrationContext();
        Assert.False(
            await check.Messages.IgnoreQueryFilters().AnyAsync(m => m.SessionId == session, Ct)
        );
    }

    [Fact]
    public async Task A_retry_finds_the_saved_answer_with_its_sources_and_what_it_cost()
    {
        var clientMessageId = Guid.CreateVersion7();
        var session = await AskAsync(_alice, null, "What was revenue?", Now, clientMessageId);
        await AskAsync(_alice, session, "And in 2023?", Now.AddMinutes(1), Guid.CreateVersion7());

        var answer = await AsAcme(s => s.FindAnswerAsync(clientMessageId, _alice.Id, Ct));

        var messages = await AsAcme(s => s.LoadMessagesAsync(session, _alice.Id, Ct));
        Assert.NotNull(answer);
        Assert.Equal(
            (messages![1].Id, session, "Answer to What was revenue? [1].", QuestionRoute.Lookup),
            (answer.MessageId, answer.SessionId, answer.Text, answer.Route)
        );
        Assert.Equal(0.0021m, answer.CostUsd); // this answer's calls, not the whole chat's
        var citation = Assert.Single(answer.Citations);
        Assert.Equal(
            (1, _report.Id, "report.pdf", 4, "Revenue was $5.2m."),
            (citation.N, citation.DocumentId, citation.FileName, citation.Page, citation.Snippet)
        );
    }

    [Fact]
    public async Task Nobody_else_finds_an_answer_by_its_client_message_id()
    {
        var clientMessageId = Guid.CreateVersion7();
        await AskAsync(_alice, null, "What was revenue?", Now, clientMessageId);

        var carol = await AsAcme(s => s.FindAnswerAsync(clientMessageId, _carol.Id, Ct));
        var bobAsAlice = await As(_globex, s => s.FindAnswerAsync(clientMessageId, _alice.Id, Ct));
        var unknown = await AsAcme(s => s.FindAnswerAsync(Guid.CreateVersion7(), _alice.Id, Ct));

        Assert.Null(carol);
        Assert.Null(bobAsAlice);
        Assert.Null(unknown);
    }

    /// <summary>Saves a question and its answer as the hub does, and returns the chat's id.</summary>
    private async Task<Guid> AskAsync(
        User user,
        Guid? sessionId,
        string question,
        DateTimeOffset askedAt,
        Guid? clientMessageId = null,
        DateTimeOffset? answeredAt = null,
        Source? source = null
    )
    {
        var id = sessionId ?? Guid.CreateVersion7();
        var exchange = new ChatExchange(
            id,
            sessionId is null,
            user.Id,
            question,
            askedAt,
            new ChatAnswer(
                Guid.CreateVersion7(),
                $"Answer to {question} [1].",
                question,
                QuestionRoute.Lookup,
                "answer.v1",
                [
                    source
                        ?? new Source(
                            1,
                            _report.Id,
                            "report.pdf",
                            3,
                            4,
                            _section.Content,
                            [new SourceMatch(_passage.Id, [Box])]
                        ),
                ],
                answeredAt ?? askedAt.AddSeconds(2)
            ),
            [
                new ModelCall(LlmPurpose.Route, new LlmUsage("haiku", 800, 45, 0, 0, 0.0001m, 900)),
                new ModelCall(
                    LlmPurpose.Answer,
                    new LlmUsage("sonnet", 900, 60, 0, 0, 0.002m, 1500)
                ),
            ],
            clientMessageId
        );

        await using var scope = db.CreateScope(user.TenantId);
        await scope.ServiceProvider.GetRequiredService<IChatStore>().SaveAsync(exchange, Ct);
        return id;
    }

    private Task<T> AsAcme<T>(Func<IChatSessions, Task<T>> action) => As(_acme, action);

    private async Task<T> As<T>(Tenant tenant, Func<IChatSessions, Task<T>> action)
    {
        await using var scope = db.CreateScope(tenant.Id);
        return await action(scope.ServiceProvider.GetRequiredService<IChatSessions>());
    }

    private static User NewUser(Tenant tenant, string name) =>
        User.Create(
            tenant.Id,
            $"{name}-{Guid.CreateVersion7():N}@{tenant.Name.ToLowerInvariant()}.test",
            "hash",
            name,
            UserRole.TenantUser,
            Now
        );
}
