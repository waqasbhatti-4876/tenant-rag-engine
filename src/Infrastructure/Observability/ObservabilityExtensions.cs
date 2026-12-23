using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using TenantRag.Application.Questions;

namespace TenantRag.Infrastructure.Observability;

public static class ObservabilityExtensions
{
    /// <summary>
    /// Traces, metrics and logs with OpenTelemetry (09 §9), shared by the Api and the Worker.
    /// They are sent over OTLP only when OTEL_EXPORTER_OTLP_ENDPOINT is set: the Aspire dashboard locally,
    /// nothing in the tests.
    /// </summary>
    public static IHostApplicationBuilder AddObservability(
        this IHostApplicationBuilder builder,
        string serviceName,
        Action<TracerProviderBuilder>? tracing = null,
        Action<MeterProviderBuilder>? metrics = null
    )
    {
        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        var openTelemetry = builder
            .Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(serviceName))
            .WithTracing(tracer =>
            {
                tracer
                    .SetSampler(new ParentBasedSampler(new SkipStandaloneClientCallsSampler()))
                    .AddSource(Telemetry.IngestionSourceName)
                    .AddSource(AskQuestionHandler.TelemetrySourceName)
                    .AddHttpClientInstrumentation() // parser and OpenAI calls (URLs only, no bodies or keys)
                    .AddNpgsql(); //SQL with parameter placeholders, never the values
                tracing?.Invoke(tracer);
            })
            .WithMetrics(meter =>
            {
                meter.AddHttpClientInstrumentation().AddRuntimeInstrumentation();
                metrics?.Invoke(meter);
            });

        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            openTelemetry.UseOtlpExporter();
        }

        return builder;
    }
}
