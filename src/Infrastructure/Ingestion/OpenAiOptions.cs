namespace TenantRag.Infrastructure.Ingestion;

public sealed class OpenAiOptions
{
    public const string SectionName = "OpenAI";

    /// <summary>Secret: user-secrets locally, SSM on the server. Never in appsettings.</summary>
    public string ApiKey { get; set; } = "";

    public Uri BaseUrl { get; set; } = new("https://api.openai.com/v1/");
    public string EmbeddingModel { get; set; } = "text-embedding-3-small";

    /// <summary>USD per 1 million input tokens (openai.com pricing, checked December 2026).</summary>
    public decimal EmbeddingPricePerMillionTokens { get; set; } = 0.02m;
}
