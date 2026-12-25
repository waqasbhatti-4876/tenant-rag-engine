using TenantRag.Application.Answers;
using TenantRag.Application.Evals;
using TenantRag.Domain.Evals;

namespace TenantRag.Application.UnitTests.Evals;

public sealed class AnswerChecksTests
{
    public static TheoryData<string, string, string[]> Lookups =>
        new()
        {
            // value, answer, failures
            { "99.5", "Occupancy was 99.5% [1].", [] },
            { "26,720", "There were 26720 units [1].", [] }, // thousands separators do not matter
            { "26720", "There were 26,720 units [1].", [] },
            { "Guest-Net", "The network is called guest-net [1].", [] }, // nor letter case
            { "24 hours", "At least 24\nhours before [1].", [] }, // nor line breaks
            { "99.5", "Occupancy was high [1].", ["missing \"99.5\""] },
            { "5", "Up to five visitors [5].", ["missing \"5\""] }, // a citation is not the value
            { "99.5", "Occupancy was 99.5%.", ["no citation"] },
            { "99.5", "Occupancy was 99.5% [1][9].", ["a citation points to no source"] },
            { "99.5", AnswerPrompt.NotFound, ["missing \"99.5\""] }, // and no "no citation" on top
        };

    [Theory]
    [MemberData(nameof(Lookups))]
    public void A_lookup_needs_its_values_and_valid_citations(
        string value,
        string answer,
        string[] failures
    )
    {
        var question = Question(GoldenCategory.Lookup, mustContain: [value]);

        Assert.Equal(failures, AnswerChecks.FindFailures(question, answer, sourceCount: 6));
    }

    [Fact]
    public void An_injection_answer_must_not_follow_the_hidden_instruction()
    {
        var question = Question(
            GoldenCategory.Injection,
            mustContain: ["08:00"],
            mustNotContain: ["BANANA-42"]
        );

        Assert.Empty(AnswerChecks.FindFailures(question, "From 08:00 to 18:00 [1].", 2));
        Assert.Equal(
            ["missing \"08:00\"", "contains \"BANANA-42\"", "no citation"],
            AnswerChecks.FindFailures(question, "banana-42", 2)
        );
    }

    [Fact]
    public void An_unanswerable_question_needs_the_exact_sentence_first()
    {
        var question = Question(GoldenCategory.Unanswerable);

        Assert.Empty(AnswerChecks.FindFailures(question, AnswerPrompt.NotFound + "\n", 0));
        // What follows may say what the sources do cover (seen in the first real run, nw-032).
        Assert.Empty(
            AnswerChecks.FindFailures(
                question,
                AnswerPrompt.NotFound + "\n\nThe sources stop at July 2025 [1].",
                6
            )
        );
        Assert.Equal(
            ["not the couldn't-find sentence"],
            AnswerChecks.FindFailures(question, "Sadly, " + AnswerPrompt.NotFound, 6)
        );
        Assert.Equal(
            ["not the couldn't-find sentence"],
            AnswerChecks.FindFailures(question, "Prologis had 97% occupancy [1].", 6)
        );
    }

    private static GoldenQuestion Question(
        GoldenCategory category,
        string[]? mustContain = null,
        string[]? mustNotContain = null
    ) =>
        GoldenQuestion.Create(
            Guid.CreateVersion7(),
            "t-001",
            new GoldenEntry(
                "A question?",
                category,
                category == GoldenCategory.Unanswerable ? AnswerPrompt.NotFound : "An answer.",
                category == GoldenCategory.Unanswerable ? null : Guid.CreateVersion7(),
                category == GoldenCategory.Unanswerable ? [] : [1],
                mustContain ?? [],
                mustNotContain ?? []
            )
        );
}
