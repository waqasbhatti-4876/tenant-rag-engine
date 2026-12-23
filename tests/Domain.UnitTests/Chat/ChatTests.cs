using TenantRag.Domain.Chat;

namespace TenantRag.Domain.UnitTests.Chat;

public sealed class ChatTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid Tenant = Guid.CreateVersion7();
    private static readonly Guid User = Guid.CreateVersion7();

    [Fact]
    public void A_chat_is_titled_with_its_first_question_on_one_line()
    {
        var session = ChatSession.Start(
            Guid.CreateVersion7(),
            Tenant,
            User,
            "  What was\n revenue   in 2024? ",
            Now
        );

        Assert.Equal("What was revenue in 2024?", session.Title);
    }

    [Fact]
    public void A_long_question_is_cut_at_a_word_for_the_title()
    {
        var question = string.Join(' ', Enumerable.Repeat("revenue", 20)); // 159 characters

        var title = ChatSession.Start(Guid.CreateVersion7(), Tenant, User, question, Now).Title;

        Assert.True(title.Length <= ChatSession.MaxTitleLength);
        Assert.EndsWith("revenue…", title, StringComparison.Ordinal);
    }

    [Fact]
    public void The_rewrite_is_kept_only_when_it_changed_the_question()
    {
        var session = Guid.CreateVersion7();

        var followUp = Message.FromUser(Tenant, session, "and in 2023?", "Revenue in 2023", Now);
        var unchanged = Message.FromUser(
            Tenant,
            session,
            "Revenue in 2023",
            "Revenue in 2023",
            Now
        );

        Assert.Equal("Revenue in 2023", followUp.RewrittenQuery);
        Assert.Null(unchanged.RewrittenQuery);
        Assert.Equal(MessageRole.User, followUp.Role);
    }

    [Fact]
    public void An_answer_keeps_the_id_the_browser_already_has()
    {
        var id = Guid.CreateVersion7();

        var answer = Message.FromAssistant(
            id,
            Tenant,
            Guid.CreateVersion7(),
            "Hi!",
            "Chat",
            null,
            Now
        );

        Assert.Equal(id, answer.Id);
        Assert.Equal(MessageRole.Assistant, answer.Role);
        Assert.Equal("Chat", answer.Route);
    }

    [Fact]
    public void Missing_parts_are_refused()
    {
        Assert.Throws<ArgumentException>(() =>
            ChatSession.Start(Guid.CreateVersion7(), Guid.Empty, User, "q", Now)
        );
        Assert.Throws<ArgumentException>(() =>
            Message.FromUser(Tenant, Guid.CreateVersion7(), " ", null, Now)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            MessageCitation.Create(
                Tenant,
                Guid.CreateVersion7(),
                0,
                null,
                Guid.CreateVersion7(),
                1,
                []
            )
        );
    }
}
