namespace TenantRag.Application.Agents;

/// <summary>The tools of the MCP server (03 §6), as an agent sees them.</summary>
public static class ToolNames
{
    public const string GetDeal = "get_deal";
    public const string SearchDealDocuments = "search_deal_documents";
    public const string GetPropertyComparables = "get_property_comparables";
    public const string CalculateLoanMetrics = "calculate_loan_metrics";

    /// <summary>The only one that changes something. No model ever gets it.</summary>
    public const string ExecuteDecision = "execute_decision";

    public static readonly IReadOnlyList<string> All =
    [
        GetDeal,
        SearchDealDocuments,
        GetPropertyComparables,
        CalculateLoanMetrics,
        ExecuteDecision,
    ];
}
