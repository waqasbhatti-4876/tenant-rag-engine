using System.Net;
using System.Text;
using Anthropic;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Domain.Tenants;
using TenantRag.Infrastructure.Ingestion;
using TenantRag.Infrastructure.Keys;
using TenantRag.Infrastructure.Llm;

namespace TenantRag.Application.UnitTests.Keys;

/// <summary>What each answer of a provider says about a key.</summary>
public sealed class AiKeyCheckerTests
{
    private const string Model =
        """{"id":"answer-model","type":"model","display_name":"M","created_at":"2026-01-01T00:00:00Z","max_input_tokens":1000,"max_tokens":1000,"capabilities":null}""";

    private const string Error =
        """{"type":"error","error":{"type":"some_error","message":"no"}}""";

    [Theory]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.OK, Model, KeyCheck.Accepted)]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.Unauthorized, Error, KeyCheck.Rejected)]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.Forbidden, Error, KeyCheck.Rejected)]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.NotFound, Error, KeyCheck.Rejected)]
    [InlineData(AiProvider.Anthropic, HttpStatusCode.TooManyRequests, Error, KeyCheck.Unreachable)]
    [InlineData(
        AiProvider.Anthropic,
        HttpStatusCode.ServiceUnavailable,
        Error,
        KeyCheck.Unreachable
    )]
    [InlineData(AiProvider.OpenAi, HttpStatusCode.OK, "{}", KeyCheck.Accepted)]
    [InlineData(AiProvider.OpenAi, HttpStatusCode.Unauthorized, "{}", KeyCheck.Rejected)]
    [InlineData(AiProvider.OpenAi, HttpStatusCode.Forbidden, "{}", KeyCheck.Rejected)]
    [InlineData(AiProvider.OpenAi, HttpStatusCode.TooManyRequests, "{}", KeyCheck.Unreachable)]
    [InlineData(
        AiProvider.OpenAi,
        HttpStatusCode.TooManyRequests,
        """{"error":{"code":"insufficient_quota"}}""", // no credit
        KeyCheck.Rejected
    )]
    public async Task Reads_the_providers_answer(
        AiProvider provider,
        HttpStatusCode status,
        string body,
        KeyCheck expected
    )
    {
        var handler = new StubHandler(() =>
            new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            }
        );

        Assert.Equal(expected, await CheckAsync(handler, provider));
        // The new key is tried, not the shared one.
        Assert.Contains("the-new-key", handler.Headers, StringComparison.Ordinal);
        Assert.DoesNotContain("shared-key", handler.Headers, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(AiProvider.Anthropic)]
    [InlineData(AiProvider.OpenAi)]
    public async Task No_connection_says_nothing_about_the_key(AiProvider provider)
    {
        var handler = new StubHandler(() => throw new HttpRequestException("no network"));

        Assert.Equal(KeyCheck.Unreachable, await CheckAsync(handler, provider));
    }

    private static Task<KeyCheck> CheckAsync(StubHandler handler, AiProvider provider) =>
        new AiKeyChecker(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openai.test/v1/") },
            new AnthropicClient
            {
                ApiKey = "shared-key",
                HttpClient = new HttpClient(handler),
                MaxRetries = 0,
            },
            Options.Create(new AnthropicOptions { AnswerModel = "answer-model" }),
            Options.Create(new OpenAiOptions())
        ).CheckAsync(provider, "the-new-key", TestContext.Current.CancellationToken);

    private sealed class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public string Headers { get; private set; } = "";

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken
        )
        {
            Headers = request.Headers.ToString();
            return Task.FromResult(respond());
        }
    }
}
