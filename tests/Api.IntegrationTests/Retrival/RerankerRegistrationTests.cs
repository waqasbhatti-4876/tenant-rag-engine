using Microsoft.Extensions.DependencyInjection;

using TenantRag.Application.Retrieval;
using TenantRag.Infrastructure.Retrieval;

namespace TenantRag.Api.IntegrationTests.Retrieval;

public sealed class RerankerRegistrationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void The_api_reranks_with_the_cross_encoder_and_a_fallback()
    {
        using var scope = factory.Services.CreateScope();

        var reranker = scope.ServiceProvider.GetRequiredService<IReranker>();

        Assert.IsType<FallbackReranker>(reranker);
    }
}