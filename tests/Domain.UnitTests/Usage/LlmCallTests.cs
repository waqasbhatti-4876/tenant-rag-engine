using TenantRag.Domain.Usage;

namespace TenantRag.Domain.UnitTests.Usage;

public sealed class LlmCallTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Create_keeps_tokens_and_cost()
    {
        var tenantId = Guid.CreateVersion7();

        var call = LlmCall.Create(
            tenantId,
            LlmPurpose.EmbedIngest,
            "text-embedding-3-small",
            1200,
            0,
            0.000024m,
            350,
            Now
        );

        Assert.Equal(tenantId, call.TenantId);
        Assert.Equal(LlmPurpose.EmbedIngest, call.Purpose);
        Assert.Equal(1200, call.InputTokens);
        Assert.Equal(0.000024m, call.CostUsd);
        Assert.Null(call.MessageId);
    }

    [Fact]
    public void Create_refuses_a_missing_tenant_or_negative_numbers()
    {
        Assert.Throws<ArgumentException>(() =>
            LlmCall.Create(Guid.Empty, LlmPurpose.Answer, "m", 1, 1, 0m, 1, Now)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LlmCall.Create(Guid.CreateVersion7(), LlmPurpose.Answer, "m", -1, 1, 0m, 1, Now)
        );
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LlmCall.Create(Guid.CreateVersion7(), LlmPurpose.Answer, "m", 1, 1, -0.01m, 1, Now)
        );
    }
}
