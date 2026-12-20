using TenantRag.Domain.Users;

namespace TenantRag.Domain.UnitTests.Users;

public class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);
    private const int MaxAttempts = 5;

    private static User NewUser() =>
        User.Create(
            Guid.CreateVersion7(),
            " Waqas@Example.COM ",
            "hash",
            "Waqas",
            UserRole.TenantUser,
            Now
        );

    [Fact]
    public void Create_normalizes_email_to_lowercase()
    {
        var user = NewUser();

        Assert.Equal("waqas@example.com", user.Email);
    }

    [Fact]
    public void Four_failed_logins_do_not_lock_the_account()
    {
        var user = NewUser();

        for (var i = 0; i < MaxAttempts - 1; i++)
        {
            user.RecordFailedLogin(Now, MaxAttempts, LockoutDuration);
        }

        Assert.False(user.IsLockedOut(Now));
        Assert.Equal(4, user.FailedLoginCount);
    }

    [Fact]
    public void Five_failed_logins_lock_the_account_for_the_lockout_duration()
    {
        var user = NewUser();

        for (int i = 0; i < MaxAttempts; i++)
        {
            user.RecordFailedLogin(Now, MaxAttempts, LockoutDuration);
        }

        Assert.True(user.IsLockedOut(Now));
        Assert.True(user.IsLockedOut(Now.AddMinutes(14)));
        Assert.False(user.IsLockedOut(Now.AddMinutes(15)));
    }

    [Fact]
    public void Successful_login_clears_failures_and_lockout()
    {
        var user = NewUser();
        for (int i = 0; i < MaxAttempts; i++)
        {
            user.RecordFailedLogin(Now, MaxAttempts, LockoutDuration);
        }

        user.RecordSuccessfulLogin();

        Assert.False(user.IsLockedOut(Now));
        Assert.Equal(0, user.FailedLoginCount);
        Assert.Null(user.LockoutUntil);
    }
}
