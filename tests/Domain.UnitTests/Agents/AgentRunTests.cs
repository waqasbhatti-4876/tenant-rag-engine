using TenantRag.Domain.Agents;
using TenantRag.Domain.Common;

namespace TenantRag.Domain.UnitTests.Agents;

public class AgentRunTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private static AgentRun NewRun() =>
        AgentRun.Queue(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            "dd.v1",
            "{}",
            Now
        );

    private static int Take(AgentRun run, DateTimeOffset? now = null) =>
        run.TryTakeLease("worker-1", now ?? Now, Minute)
        ?? throw new InvalidOperationException("The run was not free.");

    private static AgentRun RunIn(AgentRunStatus status)
    {
        var run = NewRun();
        if (status == AgentRunStatus.Queued)
            return run;
        var lease = Take(run);
        switch (status)
        {
            case AgentRunStatus.AwaitingApproval:
                run.Pause(lease);
                break;
            case AgentRunStatus.Completed:
                run.Complete(lease, Now);
                break;
            case AgentRunStatus.Closed:
                run.Close(lease, Now);
                break;
            case AgentRunStatus.Failed:
                run.Fail(lease, "api_key", "The key was refused.", Now);
                break;
            case AgentRunStatus.Cancelled:
                run.Cancel(Now);
                break;
            case AgentRunStatus.Expired:
                run.Pause(lease);
                run.Expire(Now);
                break;
        }
        return run;
    }

    [Fact]
    public void A_new_run_is_queued_and_keeps_what_it_was_started_with()
    {
        var (tenantId, dealId, userId) = (
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            Guid.CreateVersion7()
        );

        var run = AgentRun.Queue(tenantId, dealId, userId, "dd.v1", """{"loan":1}""", Now);

        Assert.Equal((tenantId, dealId, userId), (run.TenantId, run.DealId, run.StartedBy));
        Assert.Equal(("dd.v1", """{"loan":1}"""), (run.WorkflowVersion, run.Input));
        Assert.Equal((Now, Now), (run.CreatedAt, run.QueuedAt));
        Assert.Equal(AgentRunStatus.Queued, run.Status);
        Assert.Null(run.StartedAt);
    }

    [Fact]
    public void A_run_needs_all_its_ids_a_version_and_an_input()
    {
        var id = Guid.CreateVersion7();

        Assert.Throws<ArgumentException>(() => AgentRun.Queue(Guid.Empty, id, id, "v", "{}", Now));
        Assert.Throws<ArgumentException>(() => AgentRun.Queue(id, Guid.Empty, id, "v", "{}", Now));
        Assert.Throws<ArgumentException>(() => AgentRun.Queue(id, id, Guid.Empty, "v", "{}", Now));
        Assert.Throws<ArgumentException>(() => AgentRun.Queue(id, id, id, " ", "{}", Now));
        Assert.Throws<ArgumentException>(() => AgentRun.Queue(id, id, id, "v", " ", Now));
    }

    [Fact]
    public void The_normal_way_pauses_for_a_person_and_completes()
    {
        var run = NewRun();

        run.Pause(Take(run, Now.AddSeconds(5)));
        Assert.Equal(AgentRunStatus.AwaitingApproval, run.Status);
        Assert.Equal((null, null), (run.LeaseOwner, run.LeaseUntil)); // nobody is busy with it

        run.Resume(Now.AddHours(3));
        Assert.Equal(AgentRunStatus.Queued, run.Status);
        Assert.Equal(Now.AddHours(3), run.QueuedAt);

        run.Complete(Take(run, Now.AddHours(4)), Now.AddHours(5));
        Assert.Equal(AgentRunStatus.Completed, run.Status);
        Assert.Equal(
            (Now, Now.AddSeconds(5), Now.AddHours(5)),
            (run.CreatedAt, run.StartedAt, run.FinishedAt)
        );
        Assert.Equal((null, null), (run.LeaseOwner, run.LeaseUntil));
    }

    /// <summary>Every action from every status. What is not listed must be refused.</summary>
    [Theory]
    [InlineData("TakeLease", AgentRunStatus.Queued)]
    [InlineData("Pause", AgentRunStatus.Running)]
    [InlineData("Complete", AgentRunStatus.Running)]
    [InlineData("Close", AgentRunStatus.Running)]
    [InlineData("Fail", AgentRunStatus.Running)]
    [InlineData("Renew", AgentRunStatus.Running)]
    [InlineData("Resume", AgentRunStatus.AwaitingApproval)]
    [InlineData("Expire", AgentRunStatus.AwaitingApproval)]
    [InlineData(
        "Cancel",
        AgentRunStatus.Queued,
        AgentRunStatus.Running,
        AgentRunStatus.AwaitingApproval
    )]
    public void An_action_works_only_from_its_own_statuses(
        string action,
        params AgentRunStatus[] allowed
    )
    {
        foreach (var status in Enum.GetValues<AgentRunStatus>())
        {
            var run = RunIn(status);
            Assert.Equal(status, run.Status);
            var version = run.LeaseVersion;

            var worked = Try(run, action);

            Assert.True(worked == allowed.Contains(status), $"{action} from {status}: {worked}");
            if (!worked)
                Assert.Equal((status, version), (run.Status, run.LeaseVersion));
        }
    }

    private static bool Try(AgentRun run, string action)
    {
        var lease = run.LeaseVersion;
        try
        {
            switch (action)
            {
                case "TakeLease":
                    return run.TryTakeLease("worker-2", Now, Minute) is not null;
                case "Pause":
                    run.Pause(lease);
                    break;
                case "Complete":
                    run.Complete(lease, Now);
                    break;
                case "Close":
                    run.Close(lease, Now);
                    break;
                case "Fail":
                    run.Fail(lease, "code", "text", Now);
                    break;
                case "Renew":
                    run.RenewLease(lease, Now, Minute);
                    break;
                case "Resume":
                    run.Resume(Now);
                    break;
                case "Expire":
                    run.Expire(Now);
                    break;
                case "Cancel":
                    run.Cancel(Now);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action));
            }
            return true;
        }
        catch (DomainException)
        {
            return false;
        }
    }

    [Fact]
    public void Another_worker_can_take_over_only_after_the_lease_ended()
    {
        var run = NewRun();
        var first = Take(run);

        Assert.Null(run.TryTakeLease("worker-2", Now.AddSeconds(59), Minute));
        Assert.Equal("worker-1", run.LeaseOwner);

        var second = run.TryTakeLease("worker-2", Now + Minute, Minute);

        Assert.NotNull(second);
        Assert.True(second > first);
        Assert.Equal(("worker-2", Now + Minute + Minute), (run.LeaseOwner, run.LeaseUntil));
        Assert.Equal(Now, run.StartedAt); // still the first start
    }

    [Fact]
    public void A_worker_that_was_only_frozen_cannot_change_the_run_any_more()
    {
        var run = NewRun();
        var old = Take(run);
        var current = Take(run, Now + Minute);

        Assert.Throws<DomainException>(() => run.RenewLease(old, Now + Minute, Minute));
        Assert.Throws<DomainException>(() => run.Pause(old));
        Assert.Throws<DomainException>(() => run.Complete(old, Now));
        Assert.Throws<DomainException>(() => run.Close(old, Now));
        Assert.Throws<DomainException>(() => run.Fail(old, "code", "text", Now));
        Assert.Equal(AgentRunStatus.Running, run.Status);

        run.Pause(current);
        Assert.Equal(AgentRunStatus.AwaitingApproval, run.Status);
    }

    [Fact]
    public void Renewing_moves_the_end_and_keeps_the_lease()
    {
        var run = NewRun();
        var lease = Take(run);

        run.RenewLease(lease, Now.AddSeconds(30), Minute);

        Assert.Equal((lease, Now.AddSeconds(90)), (run.LeaseVersion, run.LeaseUntil));
        Assert.Null(run.TryTakeLease("worker-2", Now.AddSeconds(60), Minute));
    }

    [Theory]
    [InlineData(AgentRunStatus.Queued)]
    [InlineData(AgentRunStatus.Running)]
    [InlineData(AgentRunStatus.AwaitingApproval)]
    public void Every_status_change_from_outside_raises_the_version(AgentRunStatus status)
    {
        // Two people who act at once both start from the same version: only one save can win.
        var run = RunIn(status);
        var before = run.LeaseVersion;

        run.Cancel(Now.AddHours(1));

        Assert.True(run.LeaseVersion > before);
        Assert.Equal((AgentRunStatus.Cancelled, Now.AddHours(1)), (run.Status, run.FinishedAt));
    }

    [Fact]
    public void Resuming_and_expiring_at_once_cannot_both_win()
    {
        var resumed = RunIn(AgentRunStatus.AwaitingApproval);
        var expired = RunIn(AgentRunStatus.AwaitingApproval);
        var before = resumed.LeaseVersion;

        resumed.Resume(Now);
        expired.Expire(Now);

        Assert.True(resumed.LeaseVersion > before);
        Assert.True(expired.LeaseVersion > before);
        Assert.Equal(Now, expired.FinishedAt);
    }

    [Fact]
    public void A_failed_run_says_why()
    {
        var run = RunIn(AgentRunStatus.Failed);

        Assert.Equal(("api_key", "The key was refused."), (run.ErrorCode, run.Error));
        Assert.Equal(Now, run.FinishedAt);
    }

    [Fact]
    public void Failing_needs_a_code_and_a_text()
    {
        var run = NewRun();
        var lease = Take(run);

        Assert.Throws<ArgumentException>(() => run.Fail(lease, " ", "text", Now));
        Assert.Throws<ArgumentException>(() => run.Fail(lease, "code", " ", Now));
        Assert.Equal(AgentRunStatus.Running, run.Status);
    }

    [Fact]
    public void A_lease_needs_an_owner_and_a_duration()
    {
        var run = NewRun();

        Assert.Throws<ArgumentException>(() => run.TryTakeLease(" ", Now, Minute));
        Assert.Throws<ArgumentOutOfRangeException>(() => run.TryTakeLease("w", Now, TimeSpan.Zero));
        var lease = Take(run);
        Assert.Throws<ArgumentOutOfRangeException>(() => run.RenewLease(lease, Now, TimeSpan.Zero));
    }

    [Fact]
    public void Only_queued_running_and_waiting_runs_are_active()
    {
        var active = Enum.GetValues<AgentRunStatus>().Where(s => RunIn(s).IsActive);

        Assert.Equal(
            [AgentRunStatus.Queued, AgentRunStatus.Running, AgentRunStatus.AwaitingApproval],
            active
        );
    }
}
