using Microsoft.Extensions.DependencyInjection;
using TenantRag.Application.Retrieval;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Retrieval;

namespace TenantRag.Infrastructure.IntegrationTests.Retrieval;

public sealed class HybridSearchTests(PostgresFixture db)
    : IClassFixture<PostgresFixture>,
        IAsyncLifetime
{
    private const int Dimensions = 1536;
    private const string Question = "net operating income";
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    // The question "points" along axis 0; other chunks point more or less the same way.
    private static readonly float[] QuestionVector = Vector((0, 1f));

    private Tenant _acme = null!;
    private Tenant _globex = null!;
    private Chunk _bothMatch = null!;
    private Chunk _meaningOnly = null!;
    private Chunk _keywordOnly = null!;
    private Chunk _parent = null!;
    private Chunk _globexTwin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }

    public async ValueTask InitializeAsync()
    {
        _acme = Tenant.Create("Acme", $"acme-{Guid.CreateVersion7():N}", 10m, Now);
        _globex = Tenant.Create("Globex", $"globex-{Guid.CreateVersion7():N}", 10m, Now);
        var alice = User.Create(
            _acme.Id,
            $"alice-{Guid.CreateVersion7():N}@acme.test",
            "hash",
            "Alice",
            UserRole.TenantUser,
            Now
        );
        var bob = User.Create(
            _globex.Id,
            $"bob-{Guid.CreateVersion7():N}@globex.test",
            "hash",
            "Bob",
            UserRole.TenantUser,
            Now
        );
        var acmeDocument = Document.Create(_acme.Id, alice.Id, "acme-2024.pdf", "aaa", 100, Now);
        var globexDocument = Document.Create(
            _globex.Id,
            bob.Id,
            "globex-2024.pdf",
            "bbb",
            100,
            Now
        );

        // The parent holds the same words as its children: only children may be returned.
        _parent = Chunk.CreateParent(
            _acme.Id,
            acmeDocument.Id,
            0,
            "Results",
            "Net operating income rose to 12 million in 2024.",
            10,
            1,
            1,
            []
        );

        // Same words and same meaning as the question.
        _bothMatch = Child(
            _parent,
            1,
            "Net operating income rose to 12 million in 2024.",
            Vector((0, 1f))
        );
        // Same meaning, no shared words (e.g. a synonym).
        _meaningOnly = Child(
            _parent,
            2,
            "Earnings from rental properties grew strongly.",
            Vector((0, 1f), (1, 0.3f))
        );
        // Some shared words, unrelated meaning: points the opposite way, so it is the vector search's last result.
        _keywordOnly = Child(
            _parent,
            3,
            "The lease segment had no operating income line.",
            Vector((0, -1f))
        );

        // 60 fillers that are closer in meaning than _keywordOnly, which pushes it out of the
        // vector search's top 50: only the full-text search can still find it.
        var fillers = Enumerable
            .Range(0, 60)
            .Select(i =>
                Child(
                    _parent,
                    10 + i,
                    $"Filler paragraph number {i}.",
                    Vector((0, 0.2f), (2 + i, 1f))
                )
            )
            .ToList();

        // Globex has a chunk identical to Acme's best match: it must never show up for Acme.
        var globexParent = Chunk.CreateParent(
            _globex.Id,
            globexDocument.Id,
            0,
            "Results",
            "Net operating income rose.",
            10,
            1,
            1,
            []
        );
        _globexTwin = Child(
            globexParent,
            1,
            "Net operating income rose to 12 million in 2024.",
            Vector((0, 1f))
        );

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(
            _acme,
            _globex,
            alice,
            bob,
            acmeDocument,
            globexDocument,
            _parent,
            globexParent
        );
        migrator.AddRange(_bothMatch, _meaningOnly, _keywordOnly, _globexTwin);
        migrator.AddRange(fillers);
        await migrator.SaveChangesAsync(Ct);
    }

    [Fact]
    public async Task A_chunk_found_by_both_searches_ranks_first()
    {
        var hits = await SearchAsAcme(Question, QuestionVector);

        var top = hits[0];
        Assert.Equal(_bothMatch.Id, top.ChunkId);
        Assert.Equal(1, top.VectorRank);
        Assert.Equal(1, top.TextRank);
        Assert.Equal(2.0 / (HybridSearch.RrfK + 1), top.Score, precision: 10);
    }

    [Fact]
    public async Task Each_hit_carries_its_text_for_the_reranker()
    {
        var hits = await SearchAsAcme(Question, QuestionVector);

        Assert.Equal(_bothMatch.Content, hits.Single(h => h.ChunkId == _bothMatch.Id).Content);
        Assert.Equal(_meaningOnly.Content, hits.Single(h => h.ChunkId == _meaningOnly.Id).Content);
    }

    [Fact]
    public async Task Finds_a_chunk_by_meaning_when_no_words_match()
    {
        var hits = await SearchAsAcme(Question, QuestionVector);

        var hit = Assert.Single(hits, h => h.ChunkId == _meaningOnly.Id);
        Assert.Null(hit.TextRank);
        Assert.Equal(2, hit.VectorRank);
    }

    [Fact]
    public async Task Finds_a_chunk_by_keywords_when_its_meaning_is_far()
    {
        var hits = await SearchAsAcme(Question, QuestionVector);

        var hit = Assert.Single(hits, h => h.ChunkId == _keywordOnly.Id);
        Assert.Null(hit.VectorRank);
        Assert.Equal(2, hit.TextRank);
    }

    [Fact]
    public async Task Finds_a_chunk_that_shares_only_some_words_of_the_question()
    {
        // _keywordOnly has "operating" and "income", but not "net", "growth" or "2024".
        var hits = await SearchAsAcme(
            "What was the net operating income growth in 2024?",
            QuestionVector
        );

        var hit = Assert.Single(hits, h => h.ChunkId == _keywordOnly.Id);
        Assert.NotNull(hit.TextRank);
    }

    [Fact]
    public async Task Returns_child_chunks_only()
    {
        var hits = await SearchAsAcme(Question, QuestionVector);

        Assert.DoesNotContain(hits, h => h.ChunkId == _parent.Id);
    }

    [Fact]
    public async Task Never_returns_another_tenants_chunks()
    {
        // 08 §7: raw SQL hybrid search. Explicit tenant filter + RLS.
        var hits = await SearchAsAcme(Question, QuestionVector);

        Assert.NotEmpty(hits);
        Assert.DoesNotContain(hits, h => h.ChunkId == _globexTwin.Id);
    }

    [Fact]
    public async Task Returns_at_most_the_limit_ordered_by_score()
    {
        var hits = await SearchAsAcme(Question, QuestionVector, limit: 30);

        Assert.Equal(30, hits.Count);
        Assert.Equal(
            hits.OrderByDescending(h => h.Score).Select(h => h.Score),
            hits.Select(h => h.Score)
        );
    }

    [Theory]
    [InlineData("\"net operating\" -income OR 2024")]
    [InlineData("NOI's 2024 -- ' ; DROP TABLE chunks; ()&|!:*")]
    [InlineData("the and of")]
    public async Task Any_user_text_is_safe_to_search(string question)
    {
        // plainto_tsquery keeps only the words of any input; stop words alone just match nothing.
        var hits = await SearchAsAcme(question, QuestionVector);

        Assert.NotEmpty(hits);
    }

    [Fact]
    public async Task Refuses_to_search_without_a_tenant()
    {
        await using var scope = db.CreateScope(tenantId: null);
        var search = scope.ServiceProvider.GetRequiredService<IHybridSearch>();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            search.SearchAsync(Question, QuestionVector, 30, Ct)
        );
    }

    private async Task<IReadOnlyList<SearchHit>> SearchAsAcme(
        string question,
        float[] vector,
        int limit = 100
    )
    {
        await using var scope = db.CreateScope(_acme.Id);
        var search = scope.ServiceProvider.GetRequiredService<IHybridSearch>();
        return await search.SearchAsync(question, vector, limit, Ct);
    }

    private static Chunk Child(Chunk parent, int ordinal, string content, float[] embedding)
    {
        var child = Chunk.CreateChild(parent, ordinal, content, 10, 1, 1, []);
        child.SetEmbedding(embedding, "test");
        return child;
    }

    /// <summary>A vector that is zero except at the given positions. Cosine distance only depends on direction.</summary>
    private static float[] Vector(params (int Axis, float Value)[] parts)
    {
        var vector = new float[Dimensions];
        foreach (var (axis, value) in parts)
            vector[axis] = value;
        return vector;
    }
}
