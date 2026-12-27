using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TenantRag.Application.Questions;
using TenantRag.Infrastructure;
using TenantRag.Infrastructure.Llm;

namespace TenantRag.Api.IntegrationTests.Llm;

public sealed class QuestionPlanningRegistrationTests(ApiFactory factory)
    : IClassFixture<ApiFactory>
{
    [Fact]
    public void The_api_can_create_the_planner()
    {
        using var scope = factory.Services.CreateScope();
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<QuestionPlanner>());
    }

    [Fact]
    public void A_missing_price_stops_the_start()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Anthropic:FastModel"] = "a-model-without-a-price",
                    ["Pricing:Models:claude-haiku-5-5:Input"] = "0.10",
                }
            )
            .Build();
        using var services = new ServiceCollection()
            .AddQuestionPlanning(configuration)
            .BuildServiceProvider();

        var error = Assert.Throws<OptionsValidationException>(() =>
            services.GetRequiredService<IOptions<AnthropicOptions>>().Value
        );

        Assert.Contains("price", error.Message);
    }
}
