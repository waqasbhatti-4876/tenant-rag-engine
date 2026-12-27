using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TenantRag.Application.Keys;
using TenantRag.Application.UnitTests.Keys;
using TenantRag.Infrastructure.Ingestion;

namespace TenantRag.Application.UnitTests.Ingestion;

public sealed class OpenAiEmbeddingServiceTests
{
    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Sends_model_input_and_key_and_returns_vectors_in_input_order()
    {
        // OpenAI may list the vectors in any order: "index" says which input each belongs to.
        var handler = new StubHandler(HttpStatusCode.OK, Response(tokens: 4, (1, 0.2f), (0, 0.1f)));
        var service = CreateService(handler);

        var result = await service.EmbedAsync(["first", "second"], Ct);

        Assert.Equal("/v1/embeddings", handler.Request!.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", handler.Request.Headers.Authorization!.Scheme);
        Assert.Equal("test-key", handler.Request.Headers.Authorization.Parameter);
        using var sent = JsonDocument.Parse(handler.Body);
        Assert.Equal("text-embedding-3-small", sent.RootElement.GetProperty("model").GetString());
        Assert.Equal(
            ["first", "second"],
            sent.RootElement.GetProperty("input").EnumerateArray().Select(e => e.GetString())
        );
        Assert.Equal(0.1f, result.Vectors[0][0]);
        Assert.Equal(0.2f, result.Vectors[1][0]);
        Assert.Equal(1536, result.Vectors[0].Length);
        Assert.True(result.OwnKey);
    }

    [Fact]
    public async Task Cost_is_the_billed_tokens_times_the_price()
    {
        var service = CreateService(
            new StubHandler(HttpStatusCode.OK, Response(tokens: 500_000, (0, 0.1f)))
        );

        var result = await service.EmbedAsync(["text"], Ct);

        Assert.Equal(500_000, result.Tokens);
        Assert.Equal(0.01m, result.CostUsd); //half a million tokens at $0.02 per million
    }

    [Fact]
    public async Task Fewer_vectors_than_texts_is_an_error()
    {
        var service = CreateService(
            new StubHandler(HttpStatusCode.OK, Response(tokens: 1, (0, 0.1f)))
        );

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.EmbedAsync(["a", "b"], Ct)
        );
    }

    [Fact]
    public async Task An_error_response_throws()
    {
        var service = CreateService(
            new StubHandler(HttpStatusCode.InternalServerError, """{ "error": {} }""")
        );

        await Assert.ThrowsAsync<HttpRequestException>(() => service.EmbedAsync(["a"], Ct));
    }

    [Fact]
    public async Task A_refused_key_is_not_an_outage()
    {
        var service = CreateService(
            new StubHandler(HttpStatusCode.Unauthorized, """{ "error": {} }""")
        );

        await Assert.ThrowsAsync<AiKeyException>(() => service.EmbedAsync(["a"], Ct));
    }

    private OpenAiEmbeddingService CreateService(StubHandler handler) =>
        new(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openai.test/v1/") },
            new FixedAiKeys("test-key", isOwn: true),
            Options.Create(new OpenAiOptions { ApiKey = "shared-key" })
        );

    /// <summary>The shape of OpenAI's /v1/embeddings response, with 1536-number vectors.</summary>
    private static string Response(int tokens, params (int Index, float Value)[] vectors) =>
        JsonSerializer.Serialize(
            new
            {
                data = vectors.Select(v => new
                {
                    index = v.Index,
                    embedding = Enumerable.Repeat(v.Value, 1536),
                }),
                usage = new { prompt_tokens = tokens },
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
