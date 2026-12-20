using System.Diagnostics;
using OpenTelemetry.Trace;

namespace TenantRag.Infrastructure.Observability;

/// <summary>
/// Hangfire polls Postgres every few seconds and the status listener waits on its connection:
/// database calls with no request or job around them. Dropping client calls that start a trace
/// keeps the dashboard to traces that begin with a request or a job. Used as the root sampler of a
/// <see cref="ParentBasedSampler"/>, so inside a request or job every call is still kept.
/// </summary>
public sealed class SkipStandaloneClientCallsSampler : Sampler
{
    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters)
    {
        return new(
            samplingParameters.Kind == ActivityKind.Client
                ? SamplingDecision.Drop
                : SamplingDecision.RecordAndSample
        );
    }
}
