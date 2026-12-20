namespace TenantRag.Infrastructure.Ingestion;

public sealed class ParserOptions
{
    public const string SectionName = "Parser";

    /// <summary>The parser service, e.g. http://localhost:8000 (compose: http://parser:8000).</summary>
    public Uri BaseUrl { get; set; } = null!;

    /// <summary>
    /// A 45-page PDF with many tables took ~4.5 minutes on a laptop, and the parser does one PDF
    /// at a time, so a request may also wait for the one before it.
    /// </summary>
    public int TimeOutSeconds { get; set; } = 900;
}
