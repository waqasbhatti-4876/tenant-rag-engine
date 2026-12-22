using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using TenantRag.Application.Retrieval;
using TenantRag.Infrastructure.Retrieval;

namespace TenantRag.Application.UnitTests.Retrieval;

public sealed class RerankerTests
{
    private static readonly string[] Passages = ["first", "second", "third", "fourth"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Picks_the_best_scored_candidates_best_first()
    {
        var reranker = new FixedScores(0.1, 0.9, 0.5, 0.7);

        var best = await reranker.PickBestAsync("q", Passages, p => p, count: 2, Ct);

        Assert.Equal(["second", "fourth"], best);
    }

    [Fact]
    public async Task Equal_scores_keep_hybrid_search_order()
    {
        var reranker = new FixedScores(0.5, 0.5, 0.5, 0.5);

        var best = await reranker.PickBestAsync("q", Passages, p => p, count: 3, Ct);

        Assert.Equal(["first", "second", "third"], best);
    }

    [Fact]
    public async Task No_candidates_means_no_call_and_no_result()
    {
        var reranker = new FixedScores();

        Assert.Empty(await reranker.PickBestAsync("q", Array.Empty<string>(), p => p, 6, Ct));
        Assert.Equal(0, reranker.Calls);
    }

    [Fact]
    public async Task A_wrong_number_of_scores_is_an_error_not_a_silent_mix_up()
    {
        var reranker = new FixedScores(0.9, 0.1);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            reranker.PickBestAsync("q", Passages, p => p, 2, Ct)
        );
    }

    [Fact]
    public async Task NoOp_keeps_the_order_it_was_given()
    {
        var best = await new NoOpReranker().PickBestAsync("q", Passages, p => p, 4, Ct);

        Assert.Equal(Passages, best);
    }

    [Fact]
    public async Task Cross_encoder_posts_the_query_and_passages_and_reads_the_scores()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{ "scores": [0.25, 0.75] }""");
        var reranker = new LocalCrossEncoderReranker(
            new HttpClient(handler) { BaseAddress = new Uri("http://parser.test") }
        );

        var scores = await reranker.ScoreAsync("net income?", ["a", "b"], Ct);

        Assert.Equal([0.25, 0.75], scores);
        Assert.Equal(HttpMethod.Post, handler.Request!.Method);
        Assert.Equal("/rerank", handler.Request.RequestUri!.AbsolutePath);
        // The shape of services/parser/app/models.py RerankRequest.
        using var body = JsonDocument.Parse(handler.Body);
        Assert.Equal("net income?", body.RootElement.GetProperty("query").GetString());
        Assert.Equal(2, body.RootElement.GetProperty("passages").GetArrayLength());
    }

    [Fact]
    public async Task Falls_back_to_hybrid_order_when_the_parser_is_down()
    {
        var reranker = Fallback(new StubHandler(HttpStatusCode.ServiceUnavailable, ""));

        var best = await reranker.PickBestAsync("q", Passages, p => p, 4, Ct);

        Assert.Equal(Passages, best);
    }

    [Fact]
    public async Task Falls_back_to_hybrid_order_when_the_parser_is_too_slow()
    {
        var reranker = Fallback(
            new StubHandler(HttpStatusCode.OK, "{}", delay: TimeSpan.FromSeconds(5)),
            timeout: TimeSpan.FromMilliseconds(100)
        );

        var best = await reranker.PickBestAsync("q", Passages, p => p, 4, Ct);

        Assert.Equal(Passages, best);
    }

    [Fact]
    public async Task Stops_when_the_user_cancels_instead_of_falling_back()
    {
        var reranker = Fallback(
            new StubHandler(HttpStatusCode.OK, "{}", delay: TimeSpan.FromSeconds(5))
        );
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            reranker.ScoreAsync("q", Passages, stop.Token)
        );
    }

    private static FallbackReranker Fallback(StubHandler handler, TimeSpan? timeout = null) =>
        new(
            new LocalCrossEncoderReranker(
                new HttpClient(handler)
                {
                    BaseAddress = new Uri("http://parser.test"),
                    Timeout = timeout ?? TimeSpan.FromSeconds(30),
                }
            ),
            NullLogger<FallbackReranker>.Instance
        );

    private sealed class FixedScores(params double[] scores) : IReranker
    {
        public int Calls { get; private set; }

        public Task<IReadOnlyList<double>> ScoreAsync(
            string query,
            IReadOnlyList<string> passages,
            CancellationToken cancellationToken
        )
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<double>>(scores);
        }
    }

    /// <summary>Answers every request with one canned JSON response, optionally after a delay.</summary>
    private sealed class StubHandler(HttpStatusCode status, string body, TimeSpan? delay = null)
        : HttpMessageHandler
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
            if (delay is { } wait)
                await Task.Delay(wait, cancellationToken);

            return new HttpResponseMessage(status)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }
    }
}
