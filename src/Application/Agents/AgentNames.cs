namespace TenantRag.Application.Agents;

/// <summary>Who calls the tools. The name is also the key of the step that the calls are counted on.</summary>
public static class AgentNames
{
    public const string Valuation = "valuation";
    public const string Compliance = "compliance";
    public const string Income = "income";

    /// <summary>Not a model: the Worker itself, after a person approved.</summary>
    public const string Executor = "execute";
}
