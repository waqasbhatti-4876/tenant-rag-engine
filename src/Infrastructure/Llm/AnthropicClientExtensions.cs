using Anthropic;

namespace TenantRag.Infrastructure.Llm;

internal static class AnthropicClientExtensions
{
    /// <summary>The same client (and its connections) with another key; the shared client is not changed.</summary>
    public static IAnthropicClient WithKey(this AnthropicClient client, string key) =>
        client.WithOptions(options => options with { ApiKey = key, AuthToken = null });
}
