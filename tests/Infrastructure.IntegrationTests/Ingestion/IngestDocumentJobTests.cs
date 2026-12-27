using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TenantRag.Application.Documents;
using TenantRag.Application.Ingestion;
using TenantRag.Application.Keys;
using TenantRag.Application.Tenancy;
using TenantRag.Domain.Chunks;
using TenantRag.Domain.Documents;
using TenantRag.Domain.Tenants;
using TenantRag.Domain.Usage;
using TenantRag.Domain.Users;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.IntegrationTests.Fixtures;
using TenantRag.Infrastructure.Observability;
using TenantRag.Infrastructure.Persistence;

namespace TenantRag.Infrastructure.IntegrationTests.Ingestion;

/// <summary>The job against a real Postgres (with RLS); only the parser and the file store are fakes.</summary>
public sealed class IngestDocumentJobTests(PostgresFixture db) : IClassFixture<PostgresFixture>
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static readonly ParsedDocument TwoPages = new(
        2,
        [
            new ParsedElement(
                ParsedElementType.Heading,
                "Results",
                new BoundingBox(1, 72, 72, 200, 20)
            ),
            new(
                ParsedElementType.Paragraph,
                "Revenue grew by ten percent. Costs stayed flat.",
                new BoundingBox(1, 72, 100, 400, 40)
            ),
            new(
                ParsedElementType.Table,
                "| Year | Revenue |\n|---|---|\n| 2025 | 41.2m |",
                new BoundingBox(2, 72, 72, 400, 60)
            ),
        ]
    );

    private readonly FakeStorage _storage = new();

    private readonly FakeEmbedder _embedder = new();

    private readonly RecordingNotifier _notifier = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parses_chunks_and_saves_the_document_as_ready()
    {
        var document = await SeedDocumentAsync();
        var parser = new FakeParser(TwoPages);

        await RunJobAsync(document.TenantId, document.Id, parser);

        var (saved, chunks) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Ready, saved.Status);
        Assert.Equal(2, saved.PageCount);
        Assert.Equal(1, saved.Attempts);
        Assert.NotNull(saved.ReadyAt);

        var parent = Assert.Single(chunks, c => c.Kind == ChunkKind.Parent);
        Assert.Equal("Results", parent.Heading);
        Assert.Equal((1, 2), (parent.PageStart, parent.PageEnd));
        Assert.All(chunks.Where(c => c.Kind == ChunkKind.Child), c =>
            Assert.Equal(parent.Id, c.ParentId)
        );
        Assert.Contains(chunks, c =>
            c.Kind == ChunkKind.Child && c.Content.StartsWith("| Year |", StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Embeds_only_the_children_with_title_and_heading_and_records_the_cost()
    {
        var document = await SeedDocumentAsync();

        await RunJobAsync(document.TenantId, document.Id, new FakeParser(TwoPages));

        var (_, chunks) = await LoadAsync(document);

        Assert.All(chunks.Where(c => c.Kind == ChunkKind.Child), c =>
        {
            Assert.Equal(FakeEmbedder.Dimensions, c.Embedding!.Length);
            Assert.Equal(FakeEmbedder.ModelName, c.EmbeddingModel);
        });
        Assert.All(chunks.Where(c => c.Kind == ChunkKind.Parent), c => Assert.Null(c.Embedding));

        // "report.pdf" → title "report"; the stored content stays without the prefix.
        Assert.StartsWith("report > Results\n", _embedder.Texts[0], StringComparison.Ordinal);
        Assert.DoesNotContain(chunks, c =>
            c.Content.StartsWith("report", StringComparison.Ordinal)
        );

        var call = Assert.Single(await LoadCallsAsync(document.TenantId));
        Assert.Equal(LlmPurpose.EmbedIngest, call.Purpose);
        Assert.Equal(FakeEmbedder.ModelName, call.Model);
        Assert.Equal(_embedder.Texts.Count * 10, call.InputTokens);
        Assert.Equal(call.InputTokens * 0.00000002m, call.CostUsd);
        Assert.True(call.OwnKey);
    }

    [Fact]
    public async Task Sends_at_most_100_children_per_embedding_request()
    {
        // 150 sections of one short paragraph each → 150 children → requests of 100 and 50.
        var elements = Enumerable
            .Range(1, 150)
            .SelectMany(i =>
                new[]
                {
                    new ParsedElement(
                        ParsedElementType.Heading,
                        $"Section {i}",
                        new BoundingBox(1, 72, 72, 200, 20)
                    ),
                    new ParsedElement(
                        ParsedElementType.Paragraph,
                        $"Paragraph number {i}.",
                        new BoundingBox(1, 72, 100, 400, 20)
                    ),
                }
            )
            .ToList();
        var document = await SeedDocumentAsync();

        await RunJobAsync(
            document.TenantId,
            document.Id,
            new FakeParser(new ParsedDocument(1, elements))
        );

        Assert.Equal([100, 50], _embedder.BatchSizes);
        Assert.Equal(2, (await LoadCallsAsync(document.TenantId)).Count);
        var (saved, _) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Ready, saved.Status);
    }

    [Fact]
    public async Task Announces_every_status_with_the_embedding_progress()
    {
        // 150 children → 2 embedding batches → progress 0, 100/150, 1, then Ready.
        var elements = Enumerable
            .Range(1, 150)
            .SelectMany(i =>
                new[]
                {
                    new ParsedElement(
                        ParsedElementType.Heading,
                        $"Section {i}",
                        new BoundingBox(1, 72, 72, 200, 20)
                    ),
                    new ParsedElement(
                        ParsedElementType.Paragraph,
                        $"Paragraph number {i}.",
                        new BoundingBox(1, 72, 100, 400, 20)
                    ),
                }
            )
            .ToList();
        var document = await SeedDocumentAsync();

        await RunJobAsync(
            document.TenantId,
            document.Id,
            new FakeParser(new ParsedDocument(1, elements))
        );

        Assert.All(_notifier.Changes, c =>
            Assert.Equal((document.TenantId, document.Id), (c.TenantId, c.DocumentId))
        );
        Assert.Equal(
            [
                (DocumentStatus.Parsing, null),
                (DocumentStatus.Chunking, null),
                (DocumentStatus.Embedding, 0),
                (DocumentStatus.Embedding, 100.0 / 150),
                (DocumentStatus.Embedding, 1),
                (DocumentStatus.Ready, 1),
            ],
            _notifier
                .Changes.Select(c => (c.Status, c.Progress))
                .ToList<(DocumentStatus, double?)>()
        );
    }

    [Fact]
    public async Task Announces_a_failure_with_its_error()
    {
        var document = await SeedDocumentAsync();
        var parser = new FakeParser(
            new DocumentRejectedException("Could not read PDF: the file is corrupt.")
        );

        await RunJobAsync(document.TenantId, document.Id, parser);

        var last = _notifier.Changes[^1];
        Assert.Equal(DocumentStatus.Failed, last.Status);
        Assert.Equal("Could not read PDF: the file is corrupt.", last.Error);
    }

    [Fact]
    public async Task Traces_the_run_with_one_span_per_step()
    {
        using var spans = new SpanRecorder();
        var document = await SeedDocumentAsync();

        await RunJobAsync(document.TenantId, document.Id, new FakeParser(TwoPages));

        var root = spans.RootOf(document.Id);
        Assert.Equal(document.TenantId, root.GetTagItem("tenant.id"));
        Assert.Equal(ActivityStatusCode.Unset, root.Status);
        var steps = spans.ChildrenOf(root);
        Assert.Equal(["parse", "chunk", "embed", "save"], steps.Select(s => s.OperationName));
        Assert.Equal(2, steps[0].GetTagItem("document.pages"));
    }

    [Fact]
    public async Task A_failed_run_is_marked_as_an_error_in_its_trace()
    {
        using var spans = new SpanRecorder();
        var document = await SeedDocumentAsync();

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            RunJobAsync(
                document.TenantId,
                document.Id,
                new FakeParser(new HttpRequestException("Connection refused"))
            )
        );

        Assert.Equal(ActivityStatusCode.Error, spans.RootOf(document.Id).Status);
    }

    [Fact]
    public async Task A_second_run_replaces_chunks_left_by_an_interrupted_run()
    {
        // Simulate a crash: the document got stuck in Embedding and an old chunk is still there.
        var document = await SeedDocumentAsync(d =>
        {
            d.StartParsing();
            d.StartChunking(1);
            d.StartEmbedding();
        });
        var stale = Chunk.CreateParent(
            document.TenantId,
            document.Id,
            0,
            null,
            "stale",
            1,
            1,
            1,
            []
        );
        await using (var migrator = db.CreateMigrationContext())
        {
            migrator.Add(stale);
            await migrator.SaveChangesAsync(Ct);
        }

        await RunJobAsync(document.TenantId, document.Id, new FakeParser(TwoPages));

        var (saved, chunks) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Ready, saved.Status);
        Assert.DoesNotContain(chunks, c => c.Id == stale.Id);
        Assert.Single(chunks, c => c.Kind == ChunkKind.Parent);
    }

    [Fact]
    public async Task A_ready_document_is_not_processed_again()
    {
        var document = await SeedDocumentAsync();
        var parser = new FakeParser(TwoPages);

        await RunJobAsync(document.TenantId, document.Id, parser);
        await RunJobAsync(document.TenantId, document.Id, parser);

        Assert.Equal(1, parser.Calls);
        var (saved, _) = await LoadAsync(document);
        Assert.Equal(1, saved.Attempts);
    }

    [Fact]
    public async Task A_rejected_pdf_fails_at_once_without_a_retry()
    {
        var document = await SeedDocumentAsync();
        var parser = new FakeParser(
            new DocumentRejectedException("Could not read PDF: the file is corrupt.")
        );

        await RunJobAsync(document.TenantId, document.Id, parser); //does not throw, so Hangfire won't retry

        var (saved, chunks) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Failed, saved.Status);
        Assert.Equal("Could not read PDF: the file is corrupt.", saved.Error);
        Assert.Empty(chunks);
    }

    [Fact]
    public async Task Without_a_usable_key_the_document_fails_at_once_and_says_who_can_fix_it()
    {
        var document = await SeedDocumentAsync();
        _embedder.Failure = AiKeyException.Missing(AiProvider.OpenAi);

        await RunJobAsync(document.TenantId, document.Id, new FakeParser(TwoPages));

        var (saved, _) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Failed, saved.Status);
        Assert.Equal(1, saved.Attempts);
        Assert.Contains("Admin → Settings", saved.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_parser_outage_is_retried_and_fails_only_after_the_last_attempt()
    {
        var document = await SeedDocumentAsync();
        var parser = new FakeParser(new HttpRequestException("Connection refused"));

        // Runs 1-3 throw: Hangfire schedules the next attempt.
        for (var attempt = 1; attempt < IngestDocumentJob.MaxAttempts; attempt++)
        {
            await Assert.ThrowsAsync<HttpRequestException>(() =>
                RunJobAsync(document.TenantId, document.Id, parser)
            );
            Assert.Equal(DocumentStatus.Parsing, (await LoadAsync(document)).Document.Status);
        }

        // The last run gives up: the user sees Failed and can click Retry.
        await RunJobAsync(document.TenantId, document.Id, parser);

        var (saved, _) = await LoadAsync(document);
        Assert.Equal(DocumentStatus.Failed, saved.Status);
        Assert.Equal(IngestDocumentJob.MaxAttempts, saved.Attempts);
        Assert.Contains("after 4 attempts", saved.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_job_for_the_wrong_tenant_cannot_see_the_document()
    {
        var document = await SeedDocumentAsync();
        var otherTenant = await SeedDocumentAsync();
        var parser = new FakeParser(TwoPages);

        await RunJobAsync(otherTenant.TenantId, document.Id, parser);

        Assert.Equal(0, parser.Calls);
        Assert.Equal(DocumentStatus.Uploaded, (await LoadAsync(document)).Document.Status);
    }

    // ---- helpers ----

    /// <summary>Like the Worker: a new DI scope per job run, no tenant set yet.</summary>
    private async Task RunJobAsync(Guid tenantId, Guid documentId, IDocumentParser parser)
    {
        await using var scope = db.CreateScope();
        var job = new IngestDocumentJob(
            scope.ServiceProvider.GetRequiredService<AppDbContext>(),
            scope.ServiceProvider.GetRequiredService<TenantContext>(),
            _storage,
            parser,
            new DocumentChunker(new OpenAiTokenCounter()),
            _embedder,
            _notifier,
            TimeProvider.System,
            NullLogger<IngestDocumentJob>.Instance
        );

        await job.RunAsync(tenantId, documentId, Ct);
    }

    /// <summary>A new tenant, user and uploaded document (as migrator: RLS does not apply).</summary>
    private async Task<Document> SeedDocumentAsync(Action<Document>? prepare = null)
    {
        var tenant = Tenant.Create("Tenant", $"t-{Guid.CreateVersion7():N}", 10m, Now);
        var user = User.Create(
            tenant.Id,
            $"t-{Guid.CreateVersion7():N}@test.dmeo",
            "hash",
            "User",
            UserRole.TenantUser,
            Now
        );
        var document = Document.Create(
            tenant.Id,
            user.Id,
            "report.pdf",
            Guid.CreateVersion7().ToString("N"),
            100,
            Now
        );
        prepare?.Invoke(document);
        _storage.Files[document.StorageKey] = "%PDF-1.7 test"u8.ToArray();

        await using var migrator = db.CreateMigrationContext();
        migrator.AddRange(tenant, user, document);
        await migrator.SaveChangesAsync(Ct);
        return document;
    }

    private async Task<(Document Document, List<Chunk> Chunks)> LoadAsync(Document document)
    {
        await using var scope = db.CreateScope(document.TenantId);
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await context.Documents.SingleAsync(d => d.Id == document.Id, Ct);
        var chunks = await context
            .Chunks.Where(c => c.DocumentId == document.Id)
            .OrderBy(c => c.Ordinal)
            .ToListAsync(Ct);
        return (saved, chunks);
    }

    private async Task<List<LlmCall>> LoadCallsAsync(Guid tenantId)
    {
        await using var scope = db.CreateScope(tenantId);
        return await scope
            .ServiceProvider.GetRequiredService<AppDbContext>()
            .LlmCalls.ToListAsync(Ct);
    }

    /// <summary>Returns a fixed vector per text and bills 10 tokens per text, at the real price.</summary>
    private sealed class FakeEmbedder : IEmbeddingService
    {
        public const string ModelName = "fake-embedding";
        public const int Dimensions = 1536;

        public string Model => ModelName;

        public List<string> Texts { get; } = [];
        public List<int> BatchSizes { get; } = [];
        public Exception? Failure { get; set; }

        public Task<EmbeddingBatch> EmbedAsync(
            IReadOnlyList<string> texts,
            CancellationToken cancellationToken
        )
        {
            if (Failure is not null)
                throw Failure;
            Texts.AddRange(texts);
            BatchSizes.Add(texts.Count);
            var tokens = texts.Count * 10;
            var vectors = texts.Select(_ => Enumerable.Repeat(0.1f, Dimensions).ToArray()).ToList();
            return Task.FromResult(
                new EmbeddingBatch(vectors, tokens, tokens * 0.02m / 1_000_000m, OwnKey: true)
            );
        }
    }

    /// <summary>Collects the finished spans of our ingestion source (tests run in parallel: find yours by document id).</summary>
    private sealed class SpanRecorder : IDisposable
    {
        private readonly ConcurrentQueue<Activity> _spans = new();
        private readonly ActivityListener _listener;

        public SpanRecorder()
        {
            _listener = new ActivityListener
            {
                ShouldListenTo = SourceFilter => SourceFilter.Name == Telemetry.IngestionSourceName,
                Sample = (ref ActivityCreationOptions<ActivityContext> _) =>
                    ActivitySamplingResult.AllDataAndRecorded,
                ActivityStopped = _spans.Enqueue,
            };
            ActivitySource.AddActivityListener(_listener);
        }

        public Activity RootOf(Guid documentId) =>
            Assert.Single(_spans, s =>
                s.OperationName == "ingest document"
                && Equals(s.GetTagItem("document.id"), documentId)
            );

        public List<Activity> ChildrenOf(Activity root) =>
            [.. _spans.Where(S => S.ParentSpanId == root.SpanId).OrderBy(S => S.StartTimeUtc)];

        public void Dispose() => _listener.Dispose();
    }

    private sealed class RecordingNotifier : IDocumentStatusNotifier
    {
        public List<DocumentStatusChanged> Changes { get; } = [];

        public Task NotifyAsync(DocumentStatusChanged change, CancellationToken cancellationToken)
        {
            Changes.Add(change);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeParser : IDocumentParser
    {
        private readonly ParsedDocument? _result;
        private readonly Exception? _error;

        public FakeParser(ParsedDocument result) => _result = result;

        public FakeParser(Exception error) => _error = error;

        public int Calls { get; private set; }

        public Task<ParsedDocument> ParseAsync(
            Stream pdf,
            string fileName,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return _error is null
                ? Task.FromResult(_result!)
                : Task.FromException<ParsedDocument>(_error);
        }
    }

    private sealed class FakeStorage : IDocumentStorage
    {
        public Dictionary<string, byte[]> Files { get; } = [];

        public Task<Stream> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream>(new MemoryStream(Files[key], writable: false));

        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string key, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<bool> IsAvailableAsync(CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }
}
