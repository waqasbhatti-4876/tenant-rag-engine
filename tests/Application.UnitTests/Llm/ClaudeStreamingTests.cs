using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Application.Llm;
using TenantRag.Application.UnitTests.Keys;
using TenantRag.Infrastructure.Llm;

namespace TenantRag.Application.UnitTests.Llm;

/// <summary>The real SDK reading a fake server-sent event stream, as the Messages API sends it.</summary>
public sealed class ClaudeStreamingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Streams_the_text_then_finishes_with_the_cost()
    {
        var handler = new SseHandler(Stream("end_turn", "Net income ", "rose [1]."));

        var items = await Collect(Client(handler));

        Assert.Equal(["Net income ", "rose [1]."], items.OfType<LlmText>().Select(t => t.Text));
        var finished = Assert.IsType<LlmFinished>(items[^1]);
        Assert.True(finished.Complete);
        Assert.Equal("answer-model", finished.Usage.Model);
        Assert.Equal(2_000, finished.Usage.InputTokens);
        Assert.Equal(300, finished.Usage.OutputTokens);
        // 2,000 × $2 + 300 × $10, per million
        Assert.Equal(0.007m, finished.Usage.CostUsd);
        Assert.True(finished.Usage.OwnKey);
    }

    [Fact]
    public async Task Sends_the_answer_model_and_a_cacheable_system_prompt_without_temperature()
    {
        var handler = new SseHandler(Stream("end_turn", "ok"));

        await Collect(Client(handler));

        using var body = JsonDocument.Parse(handler.Body);
        var root = body.RootElement;
        Assert.Equal("answer-model", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.False(root.TryGetProperty("temperature", out _));
        var system = root.GetProperty("system")[0];
        Assert.Equal("the rules", system.GetProperty("text").GetString());
        Assert.Equal(
            "ephemeral",
            system.GetProperty("cache_control").GetProperty("type").GetString()
        );
    }

    [Theory]
    [InlineData("max_tokens")]
    [InlineData("refusal")]
    public async Task A_cut_off_or_declined_answer_is_not_complete(string stopReason)
    {
        var items = await Collect(Client(new SseHandler(Stream(stopReason, "Net inc"))));

        Assert.False(Assert.IsType<LlmFinished>(items[^1]).Complete);
    }

    [Fact]
    public async Task An_error_status_means_unavailable()
    {
        var handler = new SseHandler(
            """{"type":"error","error":{"type":"overloaded_error","message":"busy"}}""",
            HttpStatusCode.ServiceUnavailable
        );

        await Assert.ThrowsAsync<LlmUnavailableException>(() => Collect(Client(handler)));
    }

    [Fact]
    public async Task A_refused_key_is_not_an_outage()
    {
        var handler = new SseHandler(
            """{"type":"error","error":{"type":"authentication_error","message":"no"}}""",
            HttpStatusCode.Unauthorized
        );

        await Assert.ThrowsAsync<AiKeyException>(() => Collect(Client(handler)));
    }

    private static async Task<List<LlmStreamItem>> Collect(ClaudeClient client)
    {
        var items = new List<LlmStreamItem>();
        await foreach (var item in client.StreamAnswerAsync("the rules", "the sources", Ct))
            items.Add(item);
        return items;
    }

    private static ClaudeClient Client(SseHandler handler) =>
        new(
            new AnthropicClient
            {
                ApiKey = "shared-key",
                HttpClient = new HttpClient(handler),
                MaxRetries = 0,
            },
            new FixedAiKeys("test-key", isOwn: true),
            Options.Create(
                new AnthropicOptions { FastModel = "fast", AnswerModel = "answer-model" }
            ),
            Options.Create(
                new PricingOptions
                {
                    Models =
                    {
                        ["answer-model"] = new ModelPrice { Input = 2m, Output = 10m },
                    },
                }
            ),
            TimeProvider.System,
            NullLogger<ClaudeClient>.Instance
        );

    /// <summary>The events of one streamed message: start, a thinking block, text deltas, stop.</summary>
    private static string Stream(string stopReason, params string[] texts)
    {
        var events = new List<(string Name, object Data)>
        {
            (
                "message_start",
                new
                {
                    type = "message_start",
                    message = new
                    {
                        id = "msg_1",
                        type = "message",
                        role = "assistant",
                        model = "answer-model",
                        content = Array.Empty<object>(),
                        stop_reason = (string?)null,
                        usage = new { input_tokens = 2_000, output_tokens = 1 },
                    },
                }
            ),
            (
                "content_block_start",
                new
                {
                    type = "content_block_start",
                    index = 0,
                    content_block = new
                    {
                        type = "thinking",
                        thinking = "",
                        signature = "",
                    },
                }
            ),
            ("content_block_stop", new { type = "content_block_stop", index = 0 }),
            (
                "content_block_start",
                new
                {
                    type = "content_block_start",
                    index = 1,
                    content_block = new { type = "text", text = "" },
                }
            ),
        };
        events.AddRange(
            texts.Select(text =>
                (
                    "content_block_delta",
                    (object)
                        new
                        {
                            type = "content_block_delta",
                            index = 1,
                            delta = new { type = "text_delta", text },
                        }
                )
            )
        );
        events.Add(("content_block_stop", new { type = "content_block_stop", index = 1 }));
        events.Add(
            (
                "message_delta",
                new
                {
                    type = "message_delta",
                    delta = new { stop_reason = stopReason },
                    usage = new { output_tokens = 300 },
                }
            )
        );
        events.Add(("message_stop", new { type = "message_stop" }));

        return string.Concat(
            events.Select(e => $"event: {e.Name}\ndata: {JsonSerializer.Serialize(e.Data)}\n\n")
        );
    }

    private sealed class SseHandler(string body, HttpStatusCode status = HttpStatusCode.OK)
        : HttpMessageHandler
    {
        public string Body { get; private set; } = "";

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            var type = status == HttpStatusCode.OK ? "text/event-stream" : "application/json";
            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, type),
            };
        }
    }
}
