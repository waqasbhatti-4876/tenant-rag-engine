namespace TenantRag.Infrastructure.Llm;

public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>Secret: user-secrets locally, SSM on the server. Never in appsettings.</summary>
    public string ApiKey { get; set; } = "";

    /// <summary>Small and cheap: rewrite, route and judge.</summary>
    public string FastModel { get; set; } = "";

    /// <summary>Larger and better: the answers users read.</summary>
    public string AnswerModel { get; set; } = "";
}
