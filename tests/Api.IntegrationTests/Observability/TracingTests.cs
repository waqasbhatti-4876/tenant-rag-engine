using System.Diagnostics;
using System.Net.Http.Headers;
using TenantRag.Api.Realtime;

namespace TenantRag.Api.IntegrationTests.Observability;

/// <summary>What reaches the traces (and so the dashboard): requests yes, secrets and health probes no (08 T9).</summary>
public sealed class TracingTests(ApiFactory api) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_token_in_the_hub_url_never_reaches_the_traces()
    {
        var (_, user) = await api.SeedUserAsync();
        var token = await api.LoginAsync(user.Email);
        using var client = api.CreateClient();

        var trace = await SendInOwnTraceAsync(
            client,
            HttpMethod.Post,
            $"{ChatHub.Path}/negotiate?negotiateVersion=1&access_token={token}"
        );

        var span = await WaitForRequestSpanAsync(trace);
        Assert.DoesNotContain(span.TagObjects, tag =>
            tag.Value?.ToString()?.Contains(token, StringComparison.Ordinal) == true
        );
        Assert.Contains(
            "access_token=Redacted",
            span.GetTagItem("url.query") as string,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public async Task Health_probes_are_not_traced_but_api_calls_are()
    {
        var (_, user) = await api.SeedUserAsync();
        using var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            await api.LoginAsync(user.Email)
        );

        var health = await SendInOwnTraceAsync(client, HttpMethod.Get, "/health/live");
        var documents = await SendInOwnTraceAsync(client, HttpMethod.Get, "/api/v1/documents");

        // The documents request is traced; the earlier health probe is not.
        await WaitForRequestSpanAsync(documents);
        Assert.DoesNotContain(Snapshot(), s => s.TraceId == health);
    }

    /// <summary>
    /// Sends the request inside a new trace of our own (W3C traceparent header). Every Api in this test
    /// process reports to every exporter, and test classes run in parallel, so the trace id is how we
    /// find our span among the spans of other tests.
    /// </summary>
    private static async Task<ActivityTraceId> SendInOwnTraceAsync(
        HttpClient client,
        HttpMethod method,
        string url
    )
    {
        var traceId = ActivityTraceId.CreateRandom();
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Add("traceparent", $"00-{traceId}-{ActivitySpanId.CreateRandom()}-01");

        using var response = await client.SendAsync(request, Ct);
        response.EnsureSuccessStatusCode();
        return traceId;
    }

    /// <summary>The server span ends just after the response is sent, so give it a moment.</summary>
    private async Task<Activity> WaitForRequestSpanAsync(ActivityTraceId traceId)
    {
        for (var i = 0; i < 50; i++)
        {
            var span = Snapshot()
                .FirstOrDefault(s => s.Kind == ActivityKind.Server && s.TraceId == traceId);
            if (span is not null)
                return span;

            await Task.Delay(100, Ct);
        }

        throw new TimeoutException($"No request span in trace {traceId}.");
    }

    /// <summary>A copy: the exporter keeps adding spans while the test reads.</summary>
    private Activity[] Snapshot() => api.Spans.ToArray();
}
