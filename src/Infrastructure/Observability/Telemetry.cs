using System.Diagnostics;

namespace TenantRag.Infrastructure.Observability;

/// <summary>Our own trace sources. Span names and tags carry ids and counts, never document text (08 T9).</summary>
public static class Telemetry
{
    public const string IngestionSourceName = "TenantRag.Ingestion";

    /// <summary>One "ingest document" span per job run, with parse / chunk / embed / save inside (03 §7).</summary>
    public static readonly ActivitySource Ingestion = new(IngestionSourceName);
}
