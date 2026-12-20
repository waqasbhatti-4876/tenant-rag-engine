using System.Diagnostics;
using OpenTelemetry.Trace;
using TenantRag.Infrastructure.Observability;

namespace TenantRag.Application.UnitTests.Observability;

public sealed class SkipStandaloneClientCallsSamplerTests
{
    private readonly ParentBasedSampler _sampler = new(new SkipStandaloneClientCallsSampler());

    [Theory]
    [InlineData(ActivityKind.Server)] // an Api request
    [InlineData(ActivityKind.Internal)] // an ingestion job
    public void Keeps_requests_and_jobs(ActivityKind kind) =>
        Assert.Equal(SamplingDecision.RecordAndSample, Sample(parent: default, kind));

    [Fact]
    public void Drops_a_database_call_that_starts_a_trace()
    {
        // e.g. Hangfire polling its queue: nobody asked for it.
        Assert.Equal(SamplingDecision.Drop, Sample(parent: default, ActivityKind.Client));
    }

    [Fact]
    public void Keeps_a_database_call_inside_a_request_or_job()
    {
        var parent = new ActivityContext(
            ActivityTraceId.CreateRandom(),
            ActivitySpanId.CreateRandom(),
            ActivityTraceFlags.Recorded
        );

        Assert.Equal(SamplingDecision.RecordAndSample, Sample(parent, ActivityKind.Client));
    }

    private SamplingDecision Sample(ActivityContext parent, ActivityKind kind)
    {
        var traceId = parent == default ? ActivityTraceId.CreateRandom() : parent.TraceId;
        return _sampler
            .ShouldSample(new SamplingParameters(parent, traceId, "call", kind))
            .Decision;
    }
}
