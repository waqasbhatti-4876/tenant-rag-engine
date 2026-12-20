using TenantRag.Domain.Common;
using TenantRag.Domain.Documents;

namespace TenantRag.Domain.UnitTests.Documents;

public class DocumentTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    private static Document NewDocument() =>
        Document.Create(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "visa-guide.pdf",
            "ABC123",
            1024,
            Now
        );

    [Fact]
    public void Create_starts_as_uploaded_with_storage_key_under_the_tenant()
    {
        var tenantId = Guid.CreateVersion7();

        var document = Document.Create(
            tenantId,
            Guid.CreateVersion7(),
            " visa-guide.pdf ",
            "ABC123",
            1024,
            Now
        );

        Assert.Equal(DocumentStatus.Uploaded, document.Status);
        Assert.Equal("visa-guide.pdf", document.FileName);
        Assert.Equal("abc123", document.Sha256);
        Assert.Equal($"tenants/{tenantId}/documents/{document.Id}.pdf", document.StorageKey);
    }

    [Fact]
    public void Create_rejects_empty_tenant()
    {
        Assert.Throws<ArgumentException>(() =>
            Document.Create(Guid.Empty, Guid.CreateVersion7(), "a.pdf", "abc", 1024, Now)
        );
    }

    [Fact]
    public void Happy_path_goes_all_the_way_to_ready()
    {
        var document = NewDocument();
        var readyAt = Now.AddMinutes(2);

        document.StartParsing();
        document.StartChunking(pageCount: 12);
        document.StartEmbedding();
        document.MarkReady(readyAt);

        Assert.Equal(DocumentStatus.Ready, document.Status);
        Assert.Equal(12, document.PageCount);
        Assert.Equal(readyAt, document.ReadyAt);
        Assert.Equal(1, document.Attempts);
    }

    [Fact]
    public void Ready_document_cannot_start_parsing_again()
    {
        var document = NewDocument();
        document.StartParsing();
        document.StartChunking(12);
        document.StartEmbedding();
        document.MarkReady(Now);

        Assert.Throws<DomainException>(document.StartParsing);
    }

    [Fact]
    public void Cannot_skip_a_step()
    {
        var document = NewDocument();

        Assert.Throws<DomainException>(document.StartEmbedding);
    }

    [Fact]
    public void Crashed_job_can_restart_parsing_from_the_middle()
    {
        var document = NewDocument();
        document.StartParsing();
        document.StartChunking(12);
        document.StartEmbedding();

        document.StartParsing(); // Hangfire re-runs the job after a crash

        Assert.Equal(DocumentStatus.Parsing, document.Status);
        Assert.Equal(2, document.Attempts);
    }

    [Fact]
    public void Failed_then_retry_resets_attempts_and_error()
    {
        var document = NewDocument();
        document.StartParsing();
        document.MarkFailed("Parser timed out");

        document.ResetForRetry();

        Assert.Equal(DocumentStatus.Uploaded, document.Status);
        Assert.Equal(0, document.Attempts);
        Assert.Null(document.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void StartChunking_rejects_non_positive_page_count(int pageCount)
    {
        var document = NewDocument();
        document.StartParsing();

        Assert.Throws<ArgumentOutOfRangeException>(() => document.StartChunking(pageCount));
    }
}
