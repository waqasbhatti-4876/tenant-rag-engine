using TenantRag.Domain.Agents;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.UnitTests.Agents;

public class ApprovalTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset ExpiresAt = Now.AddDays(7);
    private static readonly Guid Analyst = Guid.CreateVersion7();
    private static readonly Guid Reviewer = Guid.CreateVersion7();

    private readonly AgentRun _run = NewRun();

    private static AgentRun NewRun(Guid? tenantId = null) =>
        AgentRun.Queue(
            tenantId ?? Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Analyst,
            "dd.v1",
            "{}",
            Now
        );

    private Approval NewApproval(Severity risk = Severity.Medium, int revision = 1) =>
        Approval.Request(
            _run.TenantId,
            _run.Id,
            revision,
            Proposal.ReferToCommittee,
            risk,
            """{"ltv":0.84}""",
            Now,
            ExpiresAt
        );

    /// <summary>What the database could hold if someone got around the methods.</summary>
    private static Approval Forge(Approval approval, string property, object? value)
    {
        typeof(Approval).GetProperty(property)!.SetValue(approval, value);
        return approval;
    }

    private static void Refused(ApprovalRefusal expected, Approval approval, Action decide)
    {
        var before = (approval.Status, approval.DecidedBy, approval.Reason, approval.Edits);

        var error = Assert.Throws<ApprovalRefusedException>(decide);

        Assert.Equal(expected, error.Refusal);
        Assert.Equal(
            before,
            (approval.Status, approval.DecidedBy, approval.Reason, approval.Edits)
        );
    }

    [Fact]
    public void A_new_approval_waits_and_keeps_the_proposal()
    {
        var approval = NewApproval(Severity.High, revision: 2);

        Assert.Equal(
            (_run.TenantId, _run.Id, 2),
            (approval.TenantId, approval.RunId, approval.Revision)
        );
        Assert.Equal(
            (Proposal.ReferToCommittee, Severity.High, """{"ltv":0.84}"""),
            (approval.Proposal, approval.RiskLevel, approval.Payload)
        );
        Assert.Equal((Now, ExpiresAt), (approval.CreatedAt, approval.ExpiresAt));
        Assert.Equal(ApprovalStatus.Pending, approval.Status);
        Assert.Null(approval.DecidedBy);
    }

    [Fact]
    public void A_request_needs_its_ids_a_revision_a_payload_and_time_to_decide()
    {
        static void Request(
            Guid tenant,
            Guid run,
            int revision,
            string payload,
            DateTimeOffset end
        ) =>
            Approval.Request(
                tenant,
                run,
                revision,
                Proposal.Decline,
                Severity.Info,
                payload,
                Now,
                end
            );
        var id = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => Request(Guid.Empty, id, 1, "{}", ExpiresAt));
        Assert.Throws<ArgumentException>(() => Request(id, Guid.Empty, 1, "{}", ExpiresAt));
        Assert.Throws<ArgumentOutOfRangeException>(() => Request(id, id, 0, "{}", ExpiresAt));
        Assert.Throws<ArgumentException>(() => Request(id, id, 1, " ", ExpiresAt));
        Assert.Throws<ArgumentOutOfRangeException>(() => Request(id, id, 1, "{}", Now));
    }

    [Fact]
    public void Approving_keeps_who_when_and_why()
    {
        var approval = NewApproval();

        approval.Approve(_run, Reviewer, " Refinancing agreed ", Now.AddHours(1));

        Assert.Equal(ApprovalStatus.Approved, approval.Status);
        Assert.Equal(
            (Reviewer, Now.AddHours(1), "Refinancing agreed"),
            (approval.DecidedBy, approval.DecidedAt, approval.Reason)
        );
    }

    [Fact]
    public void Rejecting_and_editing_are_kept_too()
    {
        var rejected = NewApproval();
        rejected.Reject(_run, Reviewer, "Wrong valuation used", Now);
        Assert.Equal(
            (ApprovalStatus.Rejected, "Wrong valuation used"),
            (rejected.Status, rejected.Reason)
        );

        var edited = NewApproval();
        edited.Edit(_run, Reviewer, """{"loanAmount":[2500000,2300000]}""", " ", Now);
        Assert.Equal(ApprovalStatus.Edited, edited.Status);
        Assert.Equal("""{"loanAmount":[2500000,2300000]}""", edited.Edits);
        Assert.Null(edited.Reason); // blank is the same as none
        Assert.Equal("""{"ltv":0.84}""", edited.Payload); // what was proposed stays as it was
    }

    [Fact]
    public void Nobody_decides_on_a_run_they_started()
    {
        var approval = NewApproval();

        Refused(ApprovalRefusal.OwnRun, approval, () => approval.Approve(_run, Analyst, "ok", Now));
        Refused(ApprovalRefusal.OwnRun, approval, () => approval.Reject(_run, Analyst, "no", Now));
        Refused(ApprovalRefusal.OwnRun, approval, () =>
            approval.Edit(_run, Analyst, "{}", "x", Now)
        );
    }

    [Fact]
    public void The_run_must_be_the_one_of_the_approval()
    {
        // Otherwise passing another run would get around the own-run rule.
        Assert.Throws<ArgumentException>(() =>
            NewApproval().Approve(NewRun(), Reviewer, "ok", Now)
        );
        Assert.Throws<ArgumentException>(() => NewApproval().Approve(_run, Guid.Empty, "ok", Now));
    }

    [Theory]
    [InlineData(Severity.Info, false)]
    [InlineData(Severity.Medium, false)]
    [InlineData(Severity.High, true)]
    [InlineData(Severity.Critical, true)]
    public void Approving_a_high_risk_needs_a_reason(Severity risk, bool needed)
    {
        var approval = NewApproval(risk);

        if (needed)
        {
            Refused(ApprovalRefusal.ReasonRequired, approval, () =>
                approval.Approve(_run, Reviewer, " ", Now)
            );
            approval.Approve(_run, Reviewer, "Known client", Now);
        }
        else
        {
            approval.Approve(_run, Reviewer, null, Now);
        }

        Assert.Equal(ApprovalStatus.Approved, approval.Status);
    }

    [Fact]
    public void Rejecting_always_needs_a_reason()
    {
        var approval = NewApproval(Severity.Info);

        Refused(ApprovalRefusal.ReasonRequired, approval, () =>
            approval.Reject(_run, Reviewer, null, Now)
        );
    }

    [Theory]
    [InlineData(ApprovalStatus.Approved, ApprovalRefusal.Closed)]
    [InlineData(ApprovalStatus.Rejected, ApprovalRefusal.Closed)]
    [InlineData(ApprovalStatus.Edited, ApprovalRefusal.Closed)]
    [InlineData(ApprovalStatus.Cancelled, ApprovalRefusal.Closed)]
    [InlineData(ApprovalStatus.Expired, ApprovalRefusal.Expired)]
    public void A_decision_is_made_once(ApprovalStatus status, ApprovalRefusal refusal)
    {
        var approval = NewApproval();
        switch (status)
        {
            case ApprovalStatus.Approved:
                approval.Approve(_run, Reviewer, "ok", Now);
                break;
            case ApprovalStatus.Rejected:
                approval.Reject(_run, Reviewer, "no", Now);
                break;
            case ApprovalStatus.Edited:
                approval.Edit(_run, Reviewer, "{}", null, Now);
                break;
            case ApprovalStatus.Cancelled:
                approval.Cancel();
                break;
            case ApprovalStatus.Expired:
                approval.Expire(ExpiresAt);
                break;
        }
        Assert.Equal(status, approval.Status);
        var other = Guid.CreateVersion7();

        Refused(refusal, approval, () => approval.Approve(_run, other, "ok", Now));
        Refused(refusal, approval, () => approval.Reject(_run, other, "no", Now));
        Refused(refusal, approval, () => approval.Edit(_run, other, "[]", "x", Now));
        Assert.Throws<DomainException>(() => approval.Expire(ExpiresAt));
        Assert.Throws<DomainException>(approval.Cancel);
        Assert.Equal(status, approval.Status);
    }

    [Fact]
    public void Too_late_is_too_late_even_before_the_expiry_job_ran()
    {
        var approval = NewApproval();

        Refused(ApprovalRefusal.Expired, approval, () =>
            approval.Approve(_run, Reviewer, "ok", ExpiresAt)
        );
        Assert.Throws<DomainException>(() => approval.Expire(ExpiresAt.AddTicks(-1)));

        approval.Approve(_run, Reviewer, "ok", ExpiresAt.AddTicks(-1));
        Assert.Equal(ApprovalStatus.Approved, approval.Status);
    }

    [Fact]
    public void A_run_can_be_edited_three_times()
    {
        for (var revision = 1; revision <= 3; revision++)
        {
            var approval = NewApproval(revision: revision);
            approval.Edit(_run, Reviewer, "{}", null, Now);
            Assert.Equal(ApprovalStatus.Edited, approval.Status);
        }

        var last = NewApproval(revision: 4);
        Refused(ApprovalRefusal.TooManyEdits, last, () =>
            last.Edit(_run, Reviewer, "{}", null, Now)
        );
        last.Approve(_run, Reviewer, "ok", Now); // it can still be approved or rejected
    }

    [Fact]
    public void An_edit_needs_figures()
    {
        Assert.Throws<ArgumentException>(() => NewApproval().Edit(_run, Reviewer, " ", "why", Now));
    }

    // ---- The decision that follows from an approval ----

    private Approval Approved()
    {
        var approval = NewApproval();
        approval.Approve(_run, Reviewer, "ok", Now);
        return approval;
    }

    private void StartRun() => _run.TryTakeLease("worker-1", Now, TimeSpan.FromMinutes(1));

    [Fact]
    public void A_decision_is_exactly_what_was_approved()
    {
        StartRun();
        var approval = Approved();

        // Executed after the expiry date: it was decided in time, and that is what counts.
        var decision = DealDecision.Record(_run, approval, ExpiresAt.AddDays(1));

        Assert.Equal(
            (_run.TenantId, _run.DealId, _run.Id, approval.Id),
            (decision.TenantId, decision.DealId, decision.RunId, decision.ApprovalId)
        );
        Assert.Equal(
            (Proposal.ReferToCommittee, """{"ltv":0.84}"""),
            (decision.Decision, decision.Payload)
        );
        Assert.Equal((Reviewer, ExpiresAt.AddDays(1)), (decision.ApprovedBy, decision.ExecutedAt));
    }

    [Fact]
    public void Nothing_is_written_without_an_approval()
    {
        StartRun();
        var rejected = NewApproval();
        rejected.Reject(_run, Reviewer, "no", Now);
        var edited = NewApproval();
        edited.Edit(_run, Reviewer, "{}", null, Now);
        var expired = NewApproval();
        expired.Expire(ExpiresAt);
        var cancelled = NewApproval();
        cancelled.Cancel();

        foreach (var approval in new[] { NewApproval(), rejected, edited, expired, cancelled })
            Assert.Throws<DomainException>(() => DealDecision.Record(_run, approval, Now));
    }

    [Fact]
    public void Nothing_is_written_when_the_run_is_not_running()
    {
        var approval = Approved();
        Assert.Throws<DomainException>(() => DealDecision.Record(_run, approval, Now)); // queued

        _run.Cancel(Now);
        Assert.Throws<DomainException>(() => DealDecision.Record(_run, approval, Now));
    }

    [Fact]
    public void An_approval_of_another_run_or_tenant_does_not_count()
    {
        var approval = Approved();
        var other = NewRun(_run.TenantId);
        other.TryTakeLease("worker-1", Now, TimeSpan.FromMinutes(1));
        Assert.Throws<DomainException>(() => DealDecision.Record(other, approval, Now));

        StartRun();
        Forge(approval, nameof(Approval.TenantId), Guid.CreateVersion7());
        Assert.Throws<DomainException>(() => DealDecision.Record(_run, approval, Now));
    }

    [Fact]
    public void A_forged_approval_is_still_refused()
    {
        StartRun();

        Approval[] forged =
        [
            Forge(NewApproval(), nameof(Approval.Status), ApprovalStatus.Approved), // by nobody
            Forge(Approved(), nameof(Approval.DecidedAt), null),
            Forge(Approved(), nameof(Approval.DecidedAt), ExpiresAt),
            Forge(Approved(), nameof(Approval.DecidedBy), Analyst),
        ];

        foreach (var approval in forged)
            Assert.Throws<DomainException>(() => DealDecision.Record(_run, approval, Now));
    }
}
