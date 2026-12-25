using TenantRag.Application.Budgets;

namespace TenantRag.Application.UnitTests.Budgets;

public sealed class BudgetStatusTests
{
    [Theory]
    [InlineData(0, 10, false, false, BudgetLevel.Ok)]
    [InlineData(7.99, 10, false, false, BudgetLevel.Ok)]
    [InlineData(8, 10, true, false, BudgetLevel.Warning)] // 80%: the warning starts
    [InlineData(9.99, 10, true, false, BudgetLevel.Warning)]
    [InlineData(10, 10, true, true, BudgetLevel.UsedUp)] // 100%: no more questions
    [InlineData(10.04, 10, true, true, BudgetLevel.UsedUp)] // passed by the questions that were already running
    [InlineData(0, 0, true, true, BudgetLevel.UsedUp)] // a budget of 0 allows nothing
    public void The_warning_starts_at_80_percent_and_questions_stop_at_100(
        double spent,
        double budget,
        bool nearlyUsedUp,
        bool usedUp,
        BudgetLevel level
    )
    {
        var status = new BudgetStatus((decimal)spent, (decimal)budget);

        Assert.Equal(
            (nearlyUsedUp, usedUp, level),
            (status.IsNearlyUsedUp, status.IsUsedUp, status.Level)
        );
    }
}
