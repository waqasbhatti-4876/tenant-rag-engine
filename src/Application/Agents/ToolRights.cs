using TenantRag.Domain.Users;

namespace TenantRag.Application.Agents;

/// <summary>
/// Which tools a call may use: what the agent needs AND what the user behind it may do (05 §5).
/// </summary>
public static class ToolRights
{
    private static readonly Dictionary<string, string[]> ByAgent = new()
    {
        [AgentNames.Valuation] =
        [
            ToolNames.GetDeal,
            ToolNames.SearchDealDocuments,
            ToolNames.GetPropertyComparables,
        ],
        [AgentNames.Compliance] = [ToolNames.GetDeal, ToolNames.SearchDealDocuments],
        [AgentNames.Income] =
        [
            ToolNames.GetDeal,
            ToolNames.SearchDealDocuments,
            ToolNames.CalculateLoanMetrics,
        ],
        [AgentNames.Executor] = [ToolNames.ExecuteDecision],
    };

    /// <returns>Empty when the role allows nothing of what the agent needs.</returns>
    public static IReadOnlyList<string> For(string agent, UserRole role)
    {
        if (!ByAgent.TryGetValue(agent, out var tools))
            throw new ArgumentException($"There is no agent '{agent}' with tools.", nameof(agent));

        return [.. tools.Where(tool => tool != ToolNames.ExecuteDecision || role.MayDecide())];
    }
}
