using System.ComponentModel.DataAnnotations;

namespace TenantRag.Infrastructure.Agents;

public sealed class RunTokenOptions
{
    public const string SectionName = "Mcp";

    /// <summary>
    /// Shared by the Worker and the MCP server, at least 32 characters. Not the login key of the Api:
    /// whoever has one of them cannot make tokens for the other.
    /// </summary>
    [Required, MinLength(32)]
    public string SigningKey { get; init; } = null!;
}
