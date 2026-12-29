using TenantRag.Domain.Agents;
using TenantRag.Domain.Chunks;

namespace TenantRag.Domain.UnitTests.Agents;

public class FindingTests
{
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly Guid RunId = Guid.CreateVersion7();

    private static readonly FindingSource Source = new(
        Guid.CreateVersion7(),
        Guid.CreateVersion7(),
        "Signature: ________",
        4,
        [new BoundingBox(4, 72, 600, 200, 14)]
    );

    private static Finding Create(
        Guid? tenantId = null,
        Guid? runId = null,
        int revision = 1,
        string code = "KYC_SIGNATURE",
        CheckOutcome result = CheckOutcome.Fail,
        Severity severity = Severity.High,
        string title = "Application not signed",
        string detail = "The signature line is empty.",
        FindingSource? source = null
    ) =>
        Finding.Create(
            tenantId ?? TenantId,
            runId ?? RunId,
            revision,
            code,
            result,
            severity,
            title,
            detail,
            source
        );

    [Fact]
    public void A_finding_from_a_document_keeps_where_it_was_read()
    {
        var finding = Create(revision: 2, source: Source);

        Assert.Equal((TenantId, RunId, 2), (finding.TenantId, finding.RunId, finding.Revision));
        Assert.Equal(
            ("KYC_SIGNATURE", CheckOutcome.Fail, Severity.High),
            (finding.CheckCode, finding.Result, finding.Severity)
        );
        Assert.Equal(
            ("Application not signed", "The signature line is empty."),
            (finding.Title, finding.Detail)
        );
        Assert.Equal((Source.DocumentId, Source.ChunkId), (finding.DocumentId, finding.ChunkId));
        Assert.Equal((Source.Quote, Source.Page), (finding.Quote, finding.Page));
        Assert.Equal(Source.BoundingBoxes, finding.BoundingBoxes);
    }

    [Fact]
    public void A_calculated_finding_has_no_source()
    {
        var finding = Create(code: "LTV_LIMIT");

        Assert.Null(finding.Quote);
        Assert.Null(finding.DocumentId);
        Assert.Null(finding.ChunkId);
        Assert.Null(finding.Page);
        Assert.Empty(finding.BoundingBoxes);
    }

    [Theory]
    [InlineData(CheckOutcome.Pass, Severity.Info, true)]
    [InlineData(CheckOutcome.Pass, Severity.Medium, false)]
    [InlineData(CheckOutcome.Fail, Severity.Info, false)]
    [InlineData(CheckOutcome.Fail, Severity.Critical, true)]
    [InlineData(CheckOutcome.NotEvidenced, Severity.Info, false)]
    [InlineData(CheckOutcome.NotEvidenced, Severity.Medium, true)]
    public void Only_a_pass_is_harmless(CheckOutcome result, Severity severity, bool allowed)
    {
        var error = Record.Exception(() => Create(result: result, severity: severity));

        Assert.Equal(allowed, error is null);
    }

    [Fact]
    public void Everything_a_reviewer_reads_is_required()
    {
        Assert.Throws<ArgumentException>(() => Create(tenantId: Guid.Empty));
        Assert.Throws<ArgumentException>(() => Create(runId: Guid.Empty));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(revision: 0));
        Assert.Throws<ArgumentException>(() => Create(code: " "));
        Assert.Throws<ArgumentException>(() => Create(title: " "));
        Assert.Throws<ArgumentException>(() => Create(detail: " "));
        Assert.Throws<ArgumentException>(() => Create(source: Source with { Quote = " " }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Create(source: Source with { Page = 0 }));
    }
}
