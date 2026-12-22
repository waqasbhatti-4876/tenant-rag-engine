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
    public void The_api_can_create_the_planner() =>
        Assert.NotNull(factory.Services.GetRequiredService<QuestionPlanner>());

    [Theory]
    [InlineData("", "claude-haiku-5-5", "ApiKey")]
    [InlineData("key", "a-model-without-a-price", "price")]
    public void A_missing_key_or_price_stops_the_start(string key, string model, string expected)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Anthropic:ApiKey"] = key,
                    ["Anthropic:FastModel"] = model,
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

        Assert.Contains(expected, error.Message);
    }
}
