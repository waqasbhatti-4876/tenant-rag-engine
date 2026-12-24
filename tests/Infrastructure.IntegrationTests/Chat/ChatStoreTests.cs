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

public sealed class ChatStoreTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private Tenant _acme = null!;
    private Tenant _globex = null!;
    private User _alice = null!;
    private User _carol = null!;
    private User _bob = null!;
    private Document _report = null!;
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
        var section = Chunk.CreateParent(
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
        _passage = Chunk.CreateChild(
            section,
            0,
            "Revenue was $5.2m.",
            10,
            4,
            4,
            [new BoundingBox(4, 72, 400, 450, 90)]
        );

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(_acme, _globex, _alice, _carol, _bob, _report, section, _passage);
        await migrator.SaveChangesAsync(Ct);
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    [Fact]
    public async Task The_first_answer_starts_a_chat_with_both_messages_the_citation_and_the_costs()
    {
        var exchange = Exchange(Guid.CreateVersion7(), isNew: true, "What was revenue?", Now);

        await SaveAsAcme(exchange);

        await using var migrator = db.CreateMigrationContext();
        var session = await migrator
            .ChatSessions.IgnoreQueryFilters()
            .SingleAsync(s => s.Id == exchange.SessionId, Ct);
        Assert.Equal(("What was revenue?", _alice.Id), (session.Title, session.UserId));

        var messages = await migrator
            .Messages.IgnoreQueryFilters()
            .Where(m => m.SessionId == exchange.SessionId)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(Ct);
        Assert.Equal([MessageRole.User, MessageRole.Assistant], messages.Select(m => m.Role));
        Assert.Equal("Revenue for Acme in 2024", messages[0].RewrittenQuery);
        Assert.Equal(exchange.Answer!.MessageId, messages[1].Id);
        Assert.Equal(("Lookup", "answer.v1"), (messages[1].Route, messages[1].PromptVersion));

        var citation = await migrator
            .MessageCitations.IgnoreQueryFilters()
            .SingleAsync(c => c.MessageId == messages[1].Id, Ct);
        Assert.Equal(
            (1, _passage.Id, _report.Id, 4),
            (citation.Ordinal, citation.ChunkId, citation.DocumentId, citation.Page)
        );
        Assert.Equal(_passage.BoundingBoxes, citation.BoundingBoxes);

        var calls = await migrator
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => c.MessageId == messages[1].Id)
            .OrderBy(c => c.CostUsd)
            .ToListAsync(Ct);
        Assert.Equal([LlmPurpose.Route, LlmPurpose.Answer], calls.Select(c => c.Purpose));
        Assert.Equal(0.0021m, calls.Sum(c => c.CostUsd));
    }

    [Fact]
    public async Task The_history_is_the_last_messages_oldest_first()
    {
        var chat = Guid.CreateVersion7();
        for (var i = 1; i <= 4; i++)
            await SaveAsAcme(Exchange(chat, isNew: i == 1, $"Question {i}", Now.AddMinutes(i)));

        var history = await HistoryAsync(_acme.Id, chat, _alice.Id, maxMessages: 6);

        Assert.Equal(
            [
                new ChatTurn(true, "Question 2"),
                new ChatTurn(false, "Answer to Question 2 [1]."),
                new ChatTurn(true, "Question 3"),
                new ChatTurn(false, "Answer to Question 3 [1]."),
                new ChatTurn(true, "Question 4"),
                new ChatTurn(false, "Answer to Question 4 [1]."),
            ],
            history
        );
    }

    [Fact]
    public async Task An_answer_saved_at_the_same_moment_as_its_question_still_comes_after_it()
    {
        var chat = Guid.CreateVersion7();
        await SaveAsAcme(Exchange(chat, isNew: true, "hello", Now, answeredAt: Now));

        var history = await HistoryAsync(_acme.Id, chat, _alice.Id, maxMessages: 6);

        Assert.Equal([true, false], history!.Select(t => t.FromUser));
    }

    [Fact]
    public async Task Only_the_user_who_started_a_chat_can_continue_it()
    {
        var chat = Guid.CreateVersion7();
        await SaveAsAcme(Exchange(chat, isNew: true, "What was revenue?", Now));

        Assert.NotNull(await HistoryAsync(_acme.Id, chat, _alice.Id, 6));
        Assert.Null(await HistoryAsync(_acme.Id, chat, _carol.Id, 6)); // same tenant, other user
        Assert.Null(await HistoryAsync(_globex.Id, chat, _bob.Id, 6)); // other tenant
        Assert.Null(await HistoryAsync(_globex.Id, chat, _alice.Id, 6)); // even with Alice's id
        Assert.Null(await HistoryAsync(_acme.Id, Guid.CreateVersion7(), _alice.Id, 6)); // unknown
    }

    [Fact]
    public async Task A_stopped_answer_saves_only_its_costs()
    {
        var exchange = Exchange(Guid.CreateVersion7(), isNew: true, "What was revenue?", Now) with
        {
            Answer = null,
        };

        await SaveAsAcme(exchange);

        await using var migrator = db.CreateMigrationContext();
        Assert.False(
            await migrator
                .ChatSessions.IgnoreQueryFilters()
                .AnyAsync(s => s.Id == exchange.SessionId, Ct)
        );
        var calls = await migrator
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => c.TenantId == _acme.Id && c.MessageId == null)
            .ToListAsync(Ct);
        Assert.Contains(calls, c => c.Purpose == LlmPurpose.Route && c.Model == "haiku");
    }

    [Fact]
    public async Task Deleting_the_document_keeps_the_answer_and_marks_its_source_removed()
    {
        // A document of its own, so the other tests keep theirs.
        var document = Document.Create(_acme.Id, _alice.Id, "old.pdf", "old", 100, Now);
        var section = Chunk.CreateParent(_acme.Id, document.Id, 0, null, "Old.", 1, 1, 1, []);
        var passage = Chunk.CreateChild(
            section,
            0,
            "Old.",
            1,
            1,
            1,
            [new BoundingBox(1, 0, 0, 10, 10)]
        );
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.AddRange(document, section, passage);
            await migrator.SaveChangesAsync(Ct);
        }

        var exchange = Exchange(
            Guid.CreateVersion7(),
            isNew: true,
            "Old?",
            Now,
            source: Source(document.Id, passage)
        );
        await SaveAsAcme(exchange);

        await using (var migrator = db.CreateMigrationContext())
        {
            await migrator
                .Documents.IgnoreQueryFilters()
                .Where(d => d.Id == document.Id)
                .ExecuteDeleteAsync(Ct);
        }

        await using var check = db.CreateMigrationContext();
        var citation = await check
            .MessageCitations.IgnoreQueryFilters()
            .SingleAsync(c => c.MessageId == exchange.Answer!.MessageId, Ct);
        Assert.Equal((null, null), (citation.ChunkId, citation.DocumentId));
        Assert.True(
            await check
                .Messages.IgnoreQueryFilters()
                .AnyAsync(m => m.Id == exchange.Answer!.MessageId, Ct)
        );
    }

    [Fact]
    public async Task A_failed_save_leaves_nothing_behind_so_the_costs_can_still_be_saved()
    {
        // The chat was deleted while the answer streamed: the answer cannot be saved into it.
        var exchange = Exchange(Guid.CreateVersion7(), isNew: false, "What was revenue?", Now);
        await using var scope = db.CreateScope(_acme.Id);
        var chats = scope.ServiceProvider.GetRequiredService<IChatStore>();

        var model = $"haiku-{Guid.CreateVersion7():N}"; // finds this test's row
        ModelCall[] calls =
        [
            new(LlmPurpose.Route, new LlmUsage(model, 800, 45, 0, 0, 0.0001m, 900)),
        ];

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            chats.SaveAsync(exchange with { Calls = calls }, Ct)
        );
        await chats.SaveAsync(exchange with { Answer = null, Calls = calls }, Ct); // what the handler does next

        await using var migrator = db.CreateMigrationContext();
        var saved = await migrator
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => c.Model == model)
            .ToListAsync(Ct);
        Assert.Null(Assert.Single(saved).MessageId);
    }

    [Fact]
    public async Task A_question_is_answered_once_however_often_it_is_asked()
    {
        // A retry that came while the first answer was still running: both answers are written.
        var clientMessageId = Guid.CreateVersion7();
        var first = Exchange(Guid.CreateVersion7(), isNew: true, "What was revenue?", Now);
        var second = Exchange(Guid.CreateVersion7(), isNew: true, "What was revenue?", Now);
        await SaveAsAcme(first with { ClientMessageId = clientMessageId });

        await Assert.ThrowsAsync<DbUpdateException>(() =>
            SaveAsAcme(second with { ClientMessageId = clientMessageId })
        );
    }

    [Fact]
    public async Task Deleting_a_chat_keeps_what_it_cost()
    {
        var exchange = Exchange(Guid.CreateVersion7(), isNew: true, "What was revenue?", Now);
        await SaveAsAcme(exchange);
        var callIds = await IdsOfCalls(exchange.Answer!.MessageId);

        await using (var migrator = db.CreateMigrationContext())
        {
            await migrator
                .ChatSessions.IgnoreQueryFilters()
                .Where(s => s.Id == exchange.SessionId)
                .ExecuteDeleteAsync(Ct);
        }

        await using var check = db.CreateMigrationContext();
        Assert.False(
            await check
                .Messages.IgnoreQueryFilters()
                .AnyAsync(m => m.SessionId == exchange.SessionId, Ct)
        );
        var calls = await check
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => callIds.Contains(c.Id))
            .ToListAsync(Ct);
        Assert.Equal(2, calls.Count);
        Assert.All(calls, c => Assert.Null(c.MessageId));
    }

    private async Task<List<Guid>> IdsOfCalls(Guid messageId)
    {
        await using var migrator = db.CreateMigrationContext();
        return await migrator
            .LlmCalls.IgnoreQueryFilters()
            .Where(c => c.MessageId == messageId)
            .Select(c => c.Id)
            .ToListAsync(Ct);
    }

    private async Task SaveAsAcme(ChatExchange exchange)
    {
        await using var scope = db.CreateScope(_acme.Id);
        await scope.ServiceProvider.GetRequiredService<IChatStore>().SaveAsync(exchange, Ct);
    }

    private async Task<IReadOnlyList<ChatTurn>?> HistoryAsync(
        Guid tenantId,
        Guid sessionId,
        Guid userId,
        int maxMessages
    )
    {
        await using var scope = db.CreateScope(tenantId);
        return await scope
            .ServiceProvider.GetRequiredService<IChatStore>()
            .LoadHistoryAsync(sessionId, userId, maxMessages, Ct);
    }

    private ChatExchange Exchange(
        Guid sessionId,
        bool isNew,
        string question,
        DateTimeOffset askedAt,
        DateTimeOffset? answeredAt = null,
        Source? source = null
    ) =>
        new(
            sessionId,
            isNew,
            _alice.Id,
            question,
            askedAt,
            new ChatAnswer(
                Guid.CreateVersion7(),
                $"Answer to {question} [1].",
                question == "What was revenue?" ? "Revenue for Acme in 2024" : question,
                QuestionRoute.Lookup,
                "answer.v1",
                [source ?? Source(_report.Id, _passage)],
                answeredAt ?? askedAt.AddSeconds(2)
            ),
            [
                new ModelCall(LlmPurpose.Route, new LlmUsage("haiku", 800, 45, 0, 0, 0.0001m, 900)),
                new ModelCall(
                    LlmPurpose.Answer,
                    new LlmUsage("sonnet", 900, 60, 0, 0, 0.002m, 1500)
                ),
            ]
        );

    private static Source Source(Guid documentId, Chunk passage) =>
        new(
            1,
            documentId,
            "report.pdf",
            3,
            4,
            "Revenue was $5.2m.",
            [new SourceMatch(passage.Id, passage.BoundingBoxes)]
        );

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
