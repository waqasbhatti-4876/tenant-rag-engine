using TenantRag.Application.Evals;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.UnitTests.Evals;

public sealed class GoldenSetTests
{
    private static readonly GoldenDocument Report = new(Guid.CreateVersion7(), "report.pdf", 105);

    [Fact]
    public void Finds_each_document_by_its_file_name()
    {
        var other = new GoldenDocument(Guid.CreateVersion7(), "other.pdf", 20);

        var check = GoldenSet.Check(
            [
                Lookup("nw-001", "report.pdf", 11),
                Lookup("nw-002", "other.pdf", 3),
                NotInTheDocuments("nw-003"),
            ],
            [Report, other]
        );

        Assert.Empty(check.Problems);
        Assert.Equal(Report.Id, check.Entries["nw-001"].ExpectedDocumentId);
        Assert.Equal(other.Id, check.Entries["nw-002"].ExpectedDocumentId);
        Assert.Null(check.Entries["nw-003"].ExpectedDocumentId);
    }

    [Fact]
    public void Lists_every_problem_at_once_and_keeps_nothing()
    {
        var twin = new GoldenDocument(Guid.CreateVersion7(), "twice.pdf", 10);

        var check = GoldenSet.Check(
            [
                Lookup("nw-001", "report.pdf", 11),
                Lookup("nw-001", "report.pdf", 12), // the same key again
                Lookup(" ", "report.pdf", 12),
                Lookup("nw-003", "Report.pdf", 12), // letter case matters
                Lookup("nw-004", "twice.pdf", 1),
                Lookup("nw-005", "report.pdf", 106, 107),
                Lookup("nw-006", "report.pdf") with
                {
                    Question = null,
                },
            ],
            [Report, twin, twin with { Id = Guid.CreateVersion7() }]
        );

        Assert.Equal(
            [
                "nw-001: the key is used twice.",
                "Question 3: the key is missing.",
                "nw-003: there is no document \"Report.pdf\".",
                "nw-004: 2 documents are called \"twice.pdf\".",
                "nw-005: page 106, 107 is after the last page (105) of \"report.pdf\".",
                "nw-006: The question is empty.",
                "nw-006: The expected pages are missing.",
            ],
            check.Problems
        );
        Assert.Empty(check.Entries);
    }

    [Fact]
    public void Pages_of_a_document_not_parsed_yet_are_not_checked()
    {
        var uploaded = Report with { PageCount = null };

        var check = GoldenSet.Check([Lookup("nw-001", "report.pdf", 500)], [uploaded]);

        Assert.Empty(check.Problems);
    }

    private static GoldenQuestionInput Lookup(string key, string document, params int[] pages) =>
        new(
            key,
            "What was the occupancy rate at the end of 2025?",
            GoldenCategory.Lookup,
            "99.5%.",
            document,
            pages,
            ["99.5"],
            null
        );

    private static GoldenQuestionInput NotInTheDocuments(string key) =>
        new(
            key,
            "What was Prologis's occupancy rate?",
            GoldenCategory.Unanswerable,
            "I couldn't find this in your documents.",
            null,
            null,
            null,
            null
        );
}
