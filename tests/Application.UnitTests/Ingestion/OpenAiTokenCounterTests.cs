using TenantRag.Infrastructure.Ingestion;

namespace TenantRag.Application.UnitTests.Ingestion;

public sealed class OpenAiTokenCounterTests
{
    [Fact]
    public void Count_like_cl100k_base()
    {
        // Example from OpenAI's tiktoken cookbook: 6 tokens in cl100k_base.
        Assert.Equal(6, new OpenAiTokenCounter().Count("tiktoken is great!"));
    }
}
