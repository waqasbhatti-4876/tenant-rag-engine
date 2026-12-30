using TenantRag.Application.Agents;
using TenantRag.Domain.Users;

namespace TenantRag.Application.UnitTests.Agents;

public class ToolRightsTests
{
    [Theory]
    [InlineData(AgentNames.Valuation, "get_deal, search_deal_documents, get_property_comparables")]
    [InlineData(AgentNames.Compliance, "get_deal, search_deal_documents")]
    [InlineData(AgentNames.Income, "get_deal, search_deal_documents, calculate_loan_metrics")]
    public void An_agent_gets_only_the_tools_it_needs(string agent, string expected)
    {
        // Reading is allowed for everyone in the tenant, so the role makes no difference here.
        foreach (var role in Enum.GetValues<UserRole>())
            Assert.Equal(expected, string.Join(", ", ToolRights.For(agent, role)));
    }

    [Theory]
    [InlineData(UserRole.TenantUser, false)]
    [InlineData(UserRole.TenantReviewer, true)]
    [InlineData(UserRole.TenantAdmin, true)]
    [InlineData(UserRole.PlatformAdmin, true)]
    public void Only_someone_who_may_decide_can_have_a_decision_executed(
        UserRole role,
        bool allowed
    )
    {
        string[] expected = allowed ? [ToolNames.ExecuteDecision] : [];

        Assert.Equal(expected, ToolRights.For(AgentNames.Executor, role));
    }

    [Theory]
    [InlineData("planner")]
    [InlineData("Valuation")]
    [InlineData("")]
    public void An_unknown_agent_gets_nothing(string agent)
    {
        Assert.Throws<ArgumentException>(() => ToolRights.For(agent, UserRole.PlatformAdmin));
    }
}
