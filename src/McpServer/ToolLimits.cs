using System.ComponentModel.DataAnnotations;

namespace TenantRag.McpServer;

/// <summary>Stops an agent that keeps calling tools (03 §7).</summary>
public sealed class ToolLimits
{
    public const string SectionName = "ToolLimits";

    [Range(1, 1000)]
    public int CallsPerStep { get; init; }

    [Range(1, 1000)]
    public int CallsPerRun { get; init; }
}
