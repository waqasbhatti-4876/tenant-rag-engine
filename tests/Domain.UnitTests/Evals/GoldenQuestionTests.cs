using TenantRag.Domain.Common;
using TenantRag.Domain.Evals;

namespace TenantRag.Domain.UnitTests.Evals;

public sealed class GoldenQuestionTests
{
    private static readonly Guid Report = Guid.CreateVersion7();

    [Fact]
    public void Create_keeps_the_entry_with_each_page_once_in_order()
    {
        var tenantId = Guid.CreateVersion7();

        var question = GoldenQuestion.Create(tenantId, " nw-001 ", Lookup(pages: [12, 11, 12]));

        Assert.Equal((tenantId, "nw-001"), (question.TenantId, question.Key));
        Assert.Equal(GoldenCategory.Lookup, question.Category);
        Assert.Equal(Report, question.ExpectedDocumentId);
        Assert.Equal([11, 12], question.ExpectedPages);
        Assert.Equal(["99.5"], question.MustContain);
    }

    [Fact]
    public void Change_says_whether_anything_changed()
    {
        var question = GoldenQuestion.Create(Guid.CreateVersion7(), "nw-001", Lookup());

        Assert.False(question.Change(Lookup()));
        Assert.True(question.Change(Lookup() with { MustContain = ["99.5%"] }));
        Assert.True(question.Change(Lookup(pages: [11, 20]) with { MustContain = ["99.5%"] }));
        Assert.Equal([11, 20], question.ExpectedPages);
    }

    [Fact]
    public void An_entry_with_a_problem_is_refused()
    {
        var unanswerableWithPages = new GoldenEntry(
            "What was Prologis's occupancy?",
            GoldenCategory.Unanswerable,
            "I couldn't find this in your documents.",
            Report,
            [3],
            [],
            []
        );

        var refused = Assert.Throws<DomainException>(() =>
            GoldenQuestion.Create(Guid.CreateVersion7(), "nw-030", unanswerableWithPages)
        );
        Assert.Contains("no document and no pages", refused.Message);
    }

    public static TheoryData<GoldenEntry, string> Problems =>
        new()
        {
            { Lookup() with { Question = " " }, "The question is empty." },
            { Lookup() with { ExpectedAnswer = "" }, "The expected answer is empty." },
            { Lookup() with { ExpectedDocumentId = null }, "The expected document is missing." },
            { Lookup(pages: []), "The expected pages are missing." },
            { Lookup(pages: [0]), "Pages start at 1." },
            { Lookup() with { MustContain = [""] }, "A value to look for is empty." },
            {
                Lookup() with
                {
                    Category = GoldenCategory.Injection,
                },
                "An injection question needs a canary in mustNotContain."
            },
        };

    [Theory]
    [MemberData(nameof(Problems))]
    public void Finds_what_is_wrong(GoldenEntry entry, string problem)
    {
        Assert.Equal([problem], entry.FindProblems());
    }

    [Fact]
    public void An_unanswerable_question_has_no_pages_either()
    {
        var entry = new GoldenEntry(
            "What was Prologis's occupancy?",
            GoldenCategory.Unanswerable,
            "I couldn't find this in your documents.",
            null,
            [3],
            [],
            []
        );

        Assert.Equal(
            ["An unanswerable question has no document and no pages."],
            entry.FindProblems()
        );
    }

    [Fact]
    public void An_unanswerable_question_needs_no_place()
    {
        var entry = new GoldenEntry(
            "What was Prologis's occupancy?",
            GoldenCategory.Unanswerable,
            "I couldn't find this in your documents.",
            null,
            [],
            [],
            []
        );

        Assert.Empty(entry.FindProblems());
    }

    private static GoldenEntry Lookup(int[]? pages = null) =>
        new(
            "What was the occupancy rate at the end of 2025?",
            GoldenCategory.Lookup,
            "99.5%.",
            Report,
            pages ?? [11],
            ["99.5"],
            []
        );
}
