using TenantRag.Domain.Audit;

namespace TenantRag.Domain.UnitTests.Audit;

public class AuditEntryTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid TenantId = Guid.CreateVersion7();
    private static readonly Guid UserId = Guid.CreateVersion7();

    [Fact]
    public void An_entry_keeps_who_did_what_to_which_deal()
    {
        var (dealId, runId, approvalId) = (
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7()
        );

        var entry = AuditEntry.Create(
            TenantId,
            AuditActorType.User,
            UserId,
            AuditAction.FiguresEdited,
            Now,
            dealId,
            runId,
            approvalId,
            """{"loanAmount":[1,2]}"""
        );

        Assert.Equal((TenantId, Now), (entry.TenantId, entry.OccurredAt));
        Assert.Equal((AuditActorType.User, UserId), (entry.ActorType, entry.ActorId));
        Assert.Equal(AuditAction.FiguresEdited, entry.Action);
        Assert.Equal((dealId, runId, approvalId), (entry.DealId, entry.RunId, entry.ApprovalId));
        Assert.Equal("""{"loanAmount":[1,2]}""", entry.Data);
    }

    [Theory]
    [InlineData(AuditActorType.User, true, true)]
    [InlineData(AuditActorType.User, false, false)]
    [InlineData(AuditActorType.Agent, false, true)]
    [InlineData(AuditActorType.Agent, true, false)]
    [InlineData(AuditActorType.System, false, true)]
    [InlineData(AuditActorType.System, true, false)]
    public void Only_a_user_has_an_id(AuditActorType actor, bool withId, bool allowed)
    {
        var error = Record.Exception(() =>
            AuditEntry.Create(TenantId, actor, withId ? UserId : null, AuditAction.RunFailed, Now)
        );

        Assert.Equal(allowed, error is null);
    }

    [Fact]
    public void An_empty_id_is_not_an_id()
    {
        const AuditAction action = AuditAction.RunStarted;

        Assert.Throws<ArgumentException>(() =>
            AuditEntry.Create(Guid.Empty, AuditActorType.System, null, action, Now)
        );
        Assert.Throws<ArgumentException>(() =>
            AuditEntry.Create(TenantId, AuditActorType.User, Guid.Empty, action, Now)
        );
    }
}
