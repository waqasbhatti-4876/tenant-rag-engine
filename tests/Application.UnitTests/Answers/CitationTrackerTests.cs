using TenantRag.Application.Answers;

namespace TenantRag.Application.UnitTests.Answers;

public sealed class CitationTrackerTests
{
    [Fact]
    public void Finds_each_marker_the_first_time()
    {
        var tracker = new CitationTracker(sourceCount: 3);

        Assert.Equal([1], tracker.Add("Revenue rose 4% [1]."));
        Assert.Equal([2, 3], tracker.Add(" Costs fell [2][3], see [1]."));
        Assert.Empty(tracker.Add(" Again [2]."));
    }

    [Fact]
    public void Finds_a_marker_that_arrives_in_pieces()
    {
        var tracker = new CitationTracker(sourceCount: 12);

        Assert.Empty(tracker.Add("Revenue rose ["));
        Assert.Empty(tracker.Add("1"));
        Assert.Equal([12], tracker.Add("2]."));
    }

    [Fact]
    public void Reads_a_list_of_sources_in_one_marker()
    {
        var tracker = new CitationTracker(sourceCount: 3);

        Assert.Equal([1, 3], tracker.Add("Both years [1, 3]."));
    }

    [Fact]
    public void Ignores_markers_that_point_to_no_source_and_other_brackets()
    {
        var tracker = new CitationTracker(sourceCount: 2);

        Assert.Empty(tracker.Add("See [0], [9], [a] and [note]."));
    }

    [Theory]
    [InlineData("Revenue rose [1].", "Revenue rose [1].", 0)]
    [InlineData("Revenue rose [9].", "Revenue rose.", 1)]
    [InlineData("Revenue rose [1][9].", "Revenue rose [1].", 1)]
    [InlineData("Revenue rose [1, 9].", "Revenue rose [1].", 1)]
    [InlineData("Revenue rose [0, 9]. Costs fell [2].", "Revenue rose. Costs fell [2].", 2)]
    [InlineData("[9] Revenue rose.", "Revenue rose.", 1)]
    public void The_saved_answer_keeps_only_markers_that_point_to_a_source(
        string answer,
        string expected,
        int removed
    )
    {
        Assert.Equal((expected, removed), CitationTracker.RemoveInvalidMarkers(answer, 2));
    }
}
