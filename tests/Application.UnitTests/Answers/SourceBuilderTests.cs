using TenantRag.Application.Answers;
using TenantRag.Domain.Chunks;

namespace TenantRag.Application.UnitTests.Answers;

public sealed class SourceBuilderTests
{
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid Report = Guid.CreateVersion7();
    private static readonly Dictionary<Guid, string> Names = new() { [Report] = "Report 2024.pdf" };

    // Every parent made with Parent() is "in the database".
    private readonly Dictionary<Guid, Chunk> _parents = [];

    [Fact]
    public void Numbers_sources_in_the_order_of_their_best_child()
    {
        var results = Parent("Results", tokens: 1_000, page: 3);
        var risks = Parent("Risks", tokens: 2_000, page: 8);

        var sources = Build([Child(risks), Child(results)]);

        Assert.Equal([1, 2], sources.Select(s => s.Number));
        Assert.Equal(["Risks", "Results"], sources.Select(s => s.Text));
        Assert.Equal("Report 2024.pdf", sources[0].DocumentName);
        Assert.Equal(8, sources[0].PageStart);
    }

    [Fact]
    public void Two_children_of_one_section_are_one_source_with_both_highlighted()
    {
        var results = Parent("Results", tokens: 1_000, page: 3);
        var first = Child(results);
        var second = Child(results);

        var sources = Build([first, Child(Parent("Risks", 2_000, 8)), second]);

        Assert.Equal(2, sources.Count);
        Assert.Equal([first.Id, second.Id], sources[0].Matches.Select(m => m.ChunkId));
        Assert.Equal(first.BoundingBoxes, sources[0].Matches[0].BoundingBoxes);
    }

    [Fact]
    public void Drops_lower_ranked_sections_over_the_token_cap()
    {
        // 1,000 + 3,500 = 4,500 tokens. Risks would make 6,500, but the smaller one after it still fits.
        var sources = Build([
            Child(Parent("Results", 1_000, 3)),
            Child(Parent("Outlook", 3_500, 12)),
            Child(Parent("Risks", 2_000, 8)),
            Child(Parent("Small", 1_000, 20)),
        ]);

        Assert.Equal(["Results", "Outlook", "Small"], sources.Select(s => s.Text));
        Assert.Equal([1, 2, 3], sources.Select(s => s.Number));
    }

    [Fact]
    public void Always_keeps_the_best_section_even_if_it_alone_is_over_the_cap()
    {
        var outlook = Parent("Outlook", 3_500, 12);

        var sources = SourceBuilder.Build([Child(outlook)], _parents, Names, maxTokens: 100);

        Assert.Equal(["Outlook"], sources.Select(s => s.Text));
    }

    [Fact]
    public void A_child_whose_parent_is_gone_is_skipped()
    {
        var gone = Chunk.CreateParent(Tenant, Report, 0, "Gone", "Gone", 10, 1, 1, []);

        var sources = Build([Child(gone), Child(Parent("Results", 1_000, 3))]);

        Assert.Equal(["Results"], sources.Select(s => s.Text));
        Assert.Equal(1, sources[0].Number);
    }

    private IReadOnlyList<Source> Build(IReadOnlyList<Chunk> children) =>
        SourceBuilder.Build(children, _parents, Names);

    private Chunk Parent(string text, int tokens, int page)
    {
        var parent = Chunk.CreateParent(Tenant, Report, 0, text, text, tokens, page, page, []);
        _parents[parent.Id] = parent;
        return parent;
    }

    private static Chunk Child(Chunk parent) =>
        Chunk.CreateChild(
            parent,
            0,
            "child",
            10,
            parent.PageStart,
            parent.PageStart,
            [new BoundingBox(parent.PageStart, 10, 20, 100, 12)]
        );
}
