using TenantRag.Application.Ingestion;
using TenantRag.Domain.Chunks;

namespace TenantRag.Application.UnitTests.Ingestion;

public sealed class DocumentChunkerTests
{
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly Guid DocumentId = Guid.CreateVersion7();

    private readonly DocumentChunker _chunker = new(new WordCounter());

    [Fact]
    public void Each_section_becomes_a_parent_with_children()
    {
        var chunks = Split(
            Heading("Results"),
            Paragraph("Income went up."),
            Heading("Outlook"),
            Paragraph("We expect growth.")
        );

        Assert.Equal(["Results", "Outlook"], Parents(chunks).Select(p => p.Heading));
        Assert.Equal(
            ["Income went up.", "We expect growth."],
            Children(chunks).Select(c => c.Content)
        );
        Assert.Equal(
            Parents(chunks).Select(p => (Guid?)p.Id),
            Children(chunks).Select(c => c.ParentId)
        );
        Assert.All(chunks, c => Assert.Equal((TenantId, DocumentId), (c.TenantId, c.DocumentId)));
        Assert.Equal([0, 1, 2, 3], chunks.Select(c => c.Ordinal));
    }

    [Fact]
    public void Headings_directly_under_each_other_are_joined()
    {
        var chunks = Split(
            Heading("Financial Statements"),
            Heading("Income statement"),
            Paragraph("Text.")
        );

        Assert.Equal(
            "Financial Statements > Income statement",
            Assert.Single(Parents(chunks)).Heading
        );
    }

    [Fact]
    public void Long_sections_respect_the_parent_and_child_limits()
    {
        var chunks = Split(Heading("Long"), Paragraph(Sentences(400)));

        Assert.True(Parents(chunks).Count > 1);
        Assert.All(Parents(chunks), p =>
            Assert.InRange(p.TokenCount, 1, DocumentChunker.ParentMaxTokens)
        );
        Assert.All(Children(chunks), c =>
            Assert.InRange(c.TokenCount, 1, DocumentChunker.ChildMaxTokens)
        );
    }

    [Fact]
    public void Neighbouring_children_overlap_by_whole_sentences()
    {
        var children = Children(Split(Paragraph(Sentences(60))));

        // 60 sentences of 10 words: the first child holds 1-30, the last 5 (50 words) are repeated
        Assert.EndsWith("Sentence 30 has exactly ten words in it to count.", children[0].Content);
        Assert.StartsWith("Sentence 26 has", children[1].Content);
    }

    [Fact]
    public void A_table_is_its_own_child()
    {
        const string table = "| Year | NOI |\n|---|---|\n| 2025 | 41.2 |";
        var chunks = Split(Paragraph("Before."), Table(table), Paragraph("After."));

        Assert.Equal(["Before.", table, "After."], Children(chunks).Select(c => c.Content));
        Assert.Equal($"Before.\n\n{table}\n\nAfter.", Assert.Single(Parents(chunks)).Content);
    }

    [Fact]
    public void A_large_table_is_split_between_rows_and_repeats_its_header()
    {
        const string header = "| Year | NOI |\n|---|---|\n";
        var rows = Enumerable.Range(1, 200).Select(i => $"| Row{i} | {i} |").ToList();

        var chunks = Split(Table(header + string.Join('\n', rows)));

        var children = Children(chunks);
        Assert.True(children.Count > 1);
        Assert.All(children, c => Assert.StartsWith(header, c.Content));
        Assert.All(children, c => Assert.InRange(c.TokenCount, 1, DocumentChunker.ChildMaxTokens));
        Assert.Equal(rows, children.SelectMany(c => c.Content[header.Length..].Split('\n')));
        Assert.Equal(header + string.Join('\n', rows), Assert.Single(Parents(chunks)).Content);
    }

    [Fact]
    public void One_endless_sentence_is_still_cut_to_size()
    {
        var chunks = Split(Paragraph(string.Join(' ', Enumerable.Repeat("word", 2000))));

        Assert.All(Children(chunks), c =>
            Assert.InRange(c.TokenCount, 1, DocumentChunker.ChildMaxTokens)
        );
        Assert.Equal(2000, Parents(chunks).Sum(p => p.TokenCount));
    }

    [Fact]
    public void Chunks_keep_the_pages_and_boxes_they_came_from()
    {
        var first = new BoundingBox(4, 72, 90, 300, 18);
        var second = new BoundingBox(5, 72, 60, 300, 40);

        var chunks = Split(
            new ParsedElement(ParsedElementType.Paragraph, "One. Two.", first),
            new ParsedElement(ParsedElementType.Paragraph, "Three.", second)
        );

        Assert.All(chunks, c =>
        {
            Assert.Equal((4, 5), (c.PageStart, c.PageEnd));
            Assert.Equal([first, second], c.BoundingBoxes); // two sentences, but box only one
        });
    }

    [Fact]
    public void A_heading_at_the_end_is_not_lost()
    {
        var chunks = Split(Paragraph("Text."), Heading("Contact us"));

        Assert.Contains(Children(chunks), c => c.Content == "Contact us");
    }

    [Fact]
    public void Layout_padding_is_removed()
    {
        var chunks = Split(
            Table("| Item      | Page |\n|-----------|------|\n| Notes........ | 10   |")
        );

        Assert.Equal(
            "| Item | Page |\n|---|---|\n| Notes... | 10 |",
            Assert.Single(Children(chunks)).Content
        );
    }

    private IReadOnlyList<Chunk> Split(params ParsedElement[] elements) =>
        _chunker.Split(TenantId, DocumentId, new ParsedDocument(10, elements));

    private static List<Chunk> Parents(IEnumerable<Chunk> chunks) =>
        [.. chunks.Where(c => c.Kind == ChunkKind.Parent)];

    private static List<Chunk> Children(IEnumerable<Chunk> chunks) =>
        [.. chunks.Where(c => c.Kind == ChunkKind.Child)];

    private static ParsedElement Heading(string text) => new(ParsedElementType.Heading, text, Box);

    private static ParsedElement Paragraph(string text) =>
        new(ParsedElementType.Paragraph, text, Box);

    private static ParsedElement Table(string markdown) =>
        new(ParsedElementType.Table, markdown, Box);

    private static readonly BoundingBox Box = new(1, 72, 90, 300, 18);

    /// <summary>Every sentence has exactly 10 words.</summary>
    private static string Sentences(int count) =>
        string.Join(
            ' ',
            Enumerable
                .Range(1, count)
                .Select(i => $"Sentence {i} has exactly ten words in it to count.")
        );

    /// <summary>1 word = 1 token, so the tests can be checked by hand.</summary>
    private sealed class WordCounter : ITokenCounter
    {
        public int Count(string text) =>
            text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
    }
}
