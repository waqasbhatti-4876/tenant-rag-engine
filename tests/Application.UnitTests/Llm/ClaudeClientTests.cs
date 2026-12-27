using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.Questions;
using TenantRag.Application.UnitTests.Keys;
using TenantRag.Infrastructure.Llm;

namespace TenantRag.Application.UnitTests.Llm;

/// <summary>The real Anthropic SDK, talking to a fake HTTP server.</summary>
public sealed class ClaudeClientTests
{
    private const string Plan =
        """{"standaloneQuery":"Compare 2024 and 2023","route":"compare","subQueries":["a 2024","a 2023"]}""";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_the_model_prompt_and_schema_but_no_temperature()
    {
        var handler = new StubHandler(HttpStatusCode.OK, Response(Plan));

        await Client(handler)
            .CompleteJsonAsync<RouteAnswer>("the system prompt", "the question", Ct);

        Assert.Equal("/v1/messages", handler.Request!.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer test-key", handler.Request.Headers.Authorization!.ToString());
        using var body = JsonDocument.Parse(handler.Body);
        var root = body.RootElement;
        Assert.Equal("test-model", root.GetProperty("model").GetString());
        Assert.Equal("the system prompt", root.GetProperty("system").GetString());
        Assert.False(root.TryGetProperty("temperature", out _)); // 400 on Claude Haiku 5.5

        var format = root.GetProperty("output_config").GetProperty("format");
        Assert.Equal("json_schema", format.GetProperty("type").GetString());
        var schema = format.GetProperty("schema").GetRawText();
        Assert.Contains("standaloneQuery", schema);
        Assert.Contains("[\"lookup\",\"compare\",\"chat\"]", schema);
    }

    [Fact]
    public async Task Reads_the_json_after_a_thinking_block()
    {
        var result = await Client(new StubHandler(HttpStatusCode.OK, Response(Plan)))
            .CompleteJsonAsync<RouteAnswer>("s", "u", Ct);

        Assert.Equal(QuestionRoute.Compare, result.Value!.Route);
        Assert.Equal("Compare 2024 and 2023", result.Value.StandaloneQuery);
        Assert.Equal(["a 2024", "a 2023"], result.Value.SubQueries);
    }

    [Fact]
    public async Task Cost_counts_every_kind_of_token_at_its_own_price()
    {
        var result = await Client(new StubHandler(HttpStatusCode.OK, Response(Plan)))
            .CompleteJsonAsync<RouteAnswer>("s", "u", Ct);

        // 1,000 × $1 + 100 × $5 + 2,000 × $1.25 + 3,000 × $0.10, per million
        Assert.Equal(0.0043m, result.Usage.CostUsd);
        Assert.Equal(1_000, result.Usage.InputTokens);
        Assert.Equal(100, result.Usage.OutputTokens);
        Assert.Equal(2_000, result.Usage.CacheWriteTokens);
        Assert.Equal(3_000, result.Usage.CacheReadTokens);
    }

    [Theory]
    [InlineData("refusal", "")]
    [InlineData("max_tokens", """{"standaloneQuery":"Comp""")]
    [InlineData("end_turn", "not json")]
    public async Task An_answer_without_usable_json_has_no_value_but_a_cost(
        string stopReason,
        string text
    )
    {
        var handler = new StubHandler(HttpStatusCode.OK, Response(text, stopReason));

        var result = await Client(handler).CompleteJsonAsync<RouteAnswer>("s", "u", Ct);

        Assert.Null(result.Value);
        Assert.True(result.Usage.CostUsd > 0);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task An_error_status_means_unavailable(HttpStatusCode status)
    {
        var handler = new StubHandler(
            status,
            """{"type":"error","error":{"type":"api_error","message":"no"}}"""
        );

        await Assert.ThrowsAsync<LlmUnavailableException>(() =>
            Client(handler).CompleteJsonAsync<RouteAnswer>("s", "u", Ct)
        );
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Asks_with_the_tenants_key_and_says_who_pays(bool isOwn)
    {
        var handler = new StubHandler(HttpStatusCode.OK, Response(Plan));

        var result = await Client(handler, new FixedAiKeys("tenant-key", isOwn))
            .CompleteJsonAsync<RouteAnswer>("s", "u", Ct);

        Assert.Contains("tenant-key", handler.Request!.Headers.ToString());
        Assert.DoesNotContain("shared-key", handler.Request.Headers.ToString());
        Assert.Equal(isOwn, result.Usage.OwnKey);
    }

    [Fact]
    public async Task A_refused_key_is_not_an_outage()
    {
        var handler = new StubHandler(
            HttpStatusCode.Unauthorized,
            """{"type":"error","error":{"type":"authentication_error","message":"no"}}"""
        );

        await Assert.ThrowsAsync<AiKeyException>(() =>
            Client(handler).CompleteJsonAsync<RouteAnswer>("s", "u", Ct)
        );
    }

    private static ClaudeClient Client(StubHandler handler, IAiKeys? keys = null) =>
        new(
            new AnthropicClient
            {
                ApiKey = "shared-key",
                HttpClient = new HttpClient(handler),
                MaxRetries = 0,
            },
            keys ?? new FixedAiKeys("test-key"),
            Options.Create(new AnthropicOptions { FastModel = "test-model" }),
            Options.Create(
                new PricingOptions
                {
                    Models =
                    {
                        ["test-model"] = new ModelPrice
                        {
                            Input = 1m,
                            Output = 5m,
                            CacheWrite = 1.25m,
                            CacheRead = 0.10m,
                        },
                    },
                }
            ),
            TimeProvider.System,
            NullLogger<ClaudeClient>.Instance
        );

    private static string Response(string text, string stopReason = "end_turn") =>
        JsonSerializer.Serialize(
            new
            {
                id = "msg_1",
                type = "message",
                role = "assistant",
                model = "test-model",
                content = new object[]
                {
                    new
                    {
                        type = "thinking",
                        thinking = "",
                        signature = "sig",
                    },
                    new { type = "text", text },
                },
                stop_reason = stopReason,
                usage = new
                {
                    input_tokens = 1_000,
                    output_tokens = 100,
                    cache_creation_input_tokens = 2_000,
                    cache_read_input_tokens = 3_000,
                },
            }
        );

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Request = request;
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }
}
